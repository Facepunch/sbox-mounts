using System;
using System.Threading;

namespace FromSoftware;

/// <summary>A picture from any archive.</summary>
abstract class PictureLoader : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var first = Read( Host );
		if ( first is null ) return null;

		// Handing over the bytes would keep all of them in memory for good, several gigabytes after a few maps. This way the
		// engine reads them again when it wants more detail. It does so on any thread, and the first time right now.
		return TextureLoader.FromDds( () => new MemoryStream( Interlocked.Exchange( ref first, null ) ?? Read( Host ), false ) );
	}

	protected abstract byte[] Read( GameMount host );

	protected static byte[] Take( ArchiveData data, Tpf.Entry entry )
	{
		var dds = data.Slice( entry.Offset, entry.Size );
		if ( !dds.StartsWith( "DDS "u8 ) )
			throw new InvalidDataException( $"{entry.Name} is not a DDS texture" );

		return dds.ToArray();
	}
}

class ArchiveTextureLoader( string archivePath, Tpf.Entry entry ) : PictureLoader
{
	protected override byte[] Read( GameMount host )
	{
		using var data = host.OpenArchive( archivePath );
		return Take( data, entry );
	}
}

/// <summary>A texture in its own TPF inside a BXF3 archive.</summary>
class SplitTextureLoader( string dataFile, Bnd3.Entry file ) : PictureLoader
{
	protected override byte[] Read( GameMount host )
	{
		using var data = ArchiveData.Open( new MemoryStream( host.ReadSplit( dataFile, file ) ) );
		var textures = Tpf.Read( data, 0, data.Length );
		return textures.Length > 0 ? Take( data, textures[0] ) : null;
	}
}

/// <summary>
/// One level of a cube map from a TPF inside a BXF3 archive. Each TPF holds the diffuse and the specular light of one
/// place, as light brighter than white in BC6H. The levels of the specular one are for rougher and rougher surfaces,
/// and are loaded separately, as the engine only makes compressed cube maps with a single one.
/// </summary>
class CubeTextureLoader( string dataFile, Bnd3.Entry file, string kind, int level ) : ResourceLoader<GameMount>
{
	/// <summary>What the names of files with cube maps start with.</summary>
	public const string Prefix = "GI_Env_";

	const int HeaderSize = 148, FormatOffset = 128, Bc6h = 95, Faces = 6;

	protected override object Load()
	{
		using var data = ArchiveData.Open( new MemoryStream( Host.ReadSplit( dataFile, file ) ) );
		var entry = Tpf.Read( data, 0, data.Length ).FirstOrDefault( x => x.Name.StartsWith( kind, StringComparison.OrdinalIgnoreCase ) );
		if ( entry.Name is null ) throw new InvalidDataException( $"{file.Name} has no {kind}" );

		if ( entry.Size < HeaderSize || !data.Slice( entry.Offset, 4 ).SequenceEqual( "DDS "u8 ) || data.Int32( entry.Offset + FormatOffset ) != Bc6h )
			throw new InvalidDataException( $"{entry.Name} is not a BC6H cube map" );

		int size = data.Int32( entry.Offset + 16 ), levels = Math.Max( 1, data.Int32( entry.Offset + 28 ) );
		if ( size is < 4 or > 4096 || levels > 13 || level >= levels ) throw new InvalidDataException( $"{entry.Name} has an unsupported size" );

		// The file has every level of a face before the next face
		int LevelSize( int x )
		{
			var blocks = (Math.Max( 1, size >> x ) + 3) / 4;
			return blocks * blocks * 16;
		}

		var faceSize = Enumerable.Range( 0, levels ).Sum( LevelSize );
		if ( HeaderSize + (long)faceSize * Faces > entry.Size ) throw new InvalidDataException( $"{entry.Name} is too short" );

		int start = Enumerable.Range( 0, level ).Sum( LevelSize ), length = LevelSize( level );
		var pixels = new byte[length * Faces];
		for ( var face = 0; face < Faces; face++ )
			data.Slice( entry.Offset + HeaderSize + (long)face * faceSize + start, length ).CopyTo( pixels.AsSpan( face * length ) );

		return Texture.CreateCube( size >> level, size >> level, ImageFormat.BC6H ).WithName( Path ).WithData( pixels ).Finish();
	}
}

using System;
using System.Numerics;

namespace EvolutionEngine.Formats;

internal enum TextureFormat : byte
{
	Bc1 = 0,
	Bc1Alpha = 1,
	Bc2 = 2,
	Bc3 = 3,
	Bc4 = 6,
	Bc5 = 7,
	Bgra8 = 10,
	A8 = 12,
	Bc7 = 34,
	Bc6h = 35
}

/// <summary>A texture's size and format. The pixels are split over two packages: F. has the largest levels and B. the rest.</summary>
internal sealed class TextureData
{
	public TextureFormat Format { get; }
	public int Width { get; }
	public int Height { get; }
	public int FullLevels { get; }
	public int Levels { get; }

	public TextureData( ReadOnlySpan<byte> header, int bodyLength, int fullLength )
	{
		var reader = new AssetReader( header );
		var type = AssetHeader.Read( ref reader ).Type;
		if ( type is AssetType.TextureArray or AssetType.VolumeTexture or AssetType.Cubemap or AssetType.ReflectionProbe ) throw new NotSupportedException( $"{type} textures are not supported" );
		int bodyLevels = reader.Byte();
		FullLevels = reader.Byte();
		Levels = FullLevels + bodyLevels;
		reader.Skip( 1 );
		Format = (TextureFormat)reader.Byte();
		if ( !Enum.IsDefined( Format ) ) throw new NotSupportedException( $"Unknown texture format {(int)Format}" );
		reader.Skip( reader.Count( 4 ) * 4 );
		Width = reader.UInt16();
		Height = reader.UInt16();

		// Many textures ship without their largest levels, so find where the stored ones fit in the chain.
		int maxLevels = BitOperations.Log2( (uint)Math.Max( Width, Height ) | 1 ) + 1;
		for ( int skipped = 0; Levels > 0 && skipped + Levels <= maxLevels; skipped++ )
		{
			if ( LevelsSize( 0, FullLevels ) == fullLength && LevelsSize( FullLevels, bodyLevels ) == bodyLength ) return;
			Width = Math.Max( 1, Width >> 1 );
			Height = Math.Max( 1, Height >> 1 );
		}
		throw new InvalidDataException( $"Texture data does not fit its header ({Format}, {FullLevels} levels in {fullLength} bytes, {bodyLevels} in {bodyLength})" );
	}

	public int LevelSize( int level )
	{
		int width = Math.Max( 1, Width >> level ), height = Math.Max( 1, Height >> level );
		int blocks = ((width + 3) / 4) * ((height + 3) / 4);
		return Format switch
		{
			TextureFormat.Bc1 or TextureFormat.Bc1Alpha or TextureFormat.Bc4 => blocks * 8,
			TextureFormat.Bgra8 => width * height * 4,
			TextureFormat.A8 => width * height,
			_ => blocks * 16
		};
	}

	/// <summary>Finds a level in the package that holds it. Each package stores its smallest level first.</summary>
	public ReadOnlySpan<byte> Level( int level, ReadOnlySpan<byte> body, ReadOnlySpan<byte> full )
	{
		bool isFull = level < FullLevels;
		int end = isFull ? FullLevels : Levels;
		return (isFull ? full : body).Slice( LevelsSize( level + 1, end - level - 1 ), LevelSize( level ) );
	}

	int LevelsSize( int first, int count )
	{
		int size = 0;
		for ( int i = first; i < first + count; i++ ) size += LevelSize( i );
		return size;
	}
}

using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount
{
	// The packed directory includes each entry's size, offset, timestamp and checksum.
	// Cache just the lookup records and WAD directories. No asset payloads or loaders.
	enum Kind : byte { Dependency, Resource, Wad }
	readonly record struct IndexedFile( NexonArchive.Entry Entry, Kind Kind, Wad Wad );

	List<IndexedFile> IndexArchive( Stream stream, ref byte[] scratch, out string key )
	{
		var directory = NexonArchive.ReadDirectoryBytes( stream, out long start );
		key = $"csnz:index:v5:{Convert.ToHexString( SHA256.HashData( directory ) )}";
		try
		{
			if ( Sandbox.FileSystem.Cache.TryGet( key, out var bytes ) )
				return ReadIndex( bytes, start );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException )
		{
			Log.Trace( $"Could not read Nexon index: {e.Message}" );
		}

		var index = BuildIndex( stream, directory, start, ref scratch );
		try
		{
			Sandbox.FileSystem.Cache.Set( key, index );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"Could not cache Nexon index: {e.Message}" );
		}
		return ReadIndex( index, start );
	}

	List<IndexedFile> ReadIndex( byte[] bytes, long start )
	{
		using var reader = new BinaryReader( new MemoryStream( bytes, writable: false ) );
		int count = reader.ReadInt32();
		if ( count < 0 || count > bytes.Length / 16 ) throw new InvalidDataException();
		var result = new List<IndexedFile>( count );
		for ( int i = 0; i < count; i++ )
		{
			var kind = (Kind)reader.ReadByte();
			var entry = new NexonArchive.Entry( reader.ReadString(), reader.ReadByte(), reader.ReadUInt32(),
				reader.ReadInt32(), reader.ReadInt32(), reader.ReadByte() );
			if ( kind > Kind.Wad || entry.Storage > 2 || entry.StoredSize < 0 || entry.Size < 0 ||
				entry.Offset + (long)entry.StoredSize > start || (entry.Storage != 2 && entry.StoredSize != entry.Size) )
				throw new InvalidDataException();

			Wad wad = null;
			if ( kind == Kind.Wad )
			{
				var header = new WadHeader { Magic = "WAD3", LumpCount = reader.ReadInt32(), DirectoryOffset = reader.ReadInt32() };
				wad = new Wad();
				var path = entry.Path;
				wad.LoadDirectory( reader, header, () => OpenWadStream( path ) );
			}
			result.Add( new( entry, kind, wad ) );
		}
		if ( reader.BaseStream.Position != bytes.Length ) throw new InvalidDataException();
		return result;
	}

	static byte[] BuildIndex( Stream archive, byte[] directory, long start, ref byte[] scratch )
	{
		using var buffer = new MemoryStream();
		using var writer = new BinaryWriter( buffer );
		int count = 0;
		writer.Write( count );
		var headerBytes = new byte[Mdl.Header.Size];
		using var header = new BinaryReader( new MemoryStream( headerBytes ) );
		foreach ( var entry in NexonArchive.ReadDirectory( directory, start ) )
		{
			var path = entry.Path;
			var relative = path.AsSpan( path.IndexOf( '/' ) + 1 );
			var extension = Path.GetExtension( relative );
			Kind kind;
			switch ( extension )
			{
				case ".mdl":
					// Numbered names can be real props. Check the Studio header instead of
					// assuming that every numbered model is an animation group.
					if ( entry.Size < headerBytes.Length ) continue;
					NexonArchive.ReadInto( archive, entry, headerBytes );
					header.BaseStream.Position = 0;
					var studio = new Mdl.Header( header );
					if ( !studio.IsStudioModel && studio.Id != 0x51534449 ) continue; // IDSQ sequence group
					kind = studio.IsStudioModel && studio.NumBodyParts > 0 ? Kind.Resource : Kind.Dependency;
					break;
				case ".wad":
					if ( entry.Size < 12 ) continue;
					kind = Kind.Wad;
					break;
				// Empty PCM placeholders contain only the 44-byte WAV header.
				case ".wav" when entry.Size > 44:
				case ".bsp":
				case ".spr":
				case ".mp3" when relative.StartsWith( "media/", StringComparison.OrdinalIgnoreCase ):
					kind = Kind.Resource;
					break;
				case ".bmp" when relative.StartsWith( "models/texture/#", StringComparison.OrdinalIgnoreCase ):
				case ".txt":
				case ".csv":
				case ".json":
				case ".tga" or ".bmp" when relative.StartsWith( "gfx/", StringComparison.OrdinalIgnoreCase ) ||
					relative.StartsWith( "sprites/", StringComparison.OrdinalIgnoreCase ):
				case ".lmp":
					kind = Kind.Dependency;
					break;
				default:
					continue;
			}

			long record = buffer.Position;
			writer.Write( (byte)kind );
			writer.Write( path );
			writer.Write( (byte)entry.Storage );
			writer.Write( entry.Offset );
			writer.Write( entry.StoredSize );
			writer.Write( entry.Size );
			writer.Write( entry.PathSeed );
			if ( kind == Kind.Wad && !WriteWadDirectory( archive, entry, writer, ref scratch ) )
			{
				buffer.SetLength( record );
				continue;
			}
			count++;
		}
		buffer.Position = 0;
		writer.Write( count );
		return buffer.ToArray();
	}

	// Reuse one workspace across archives, released as soon as discovery ends.
	// The shared pool would otherwise retain a large buffer for each size class.
	static bool WriteWadDirectory( Stream archive, NexonArchive.Entry entry, BinaryWriter writer, ref byte[] scratch )
	{
		int length = checked(entry.Size + entry.StoredSize);
		if ( scratch.Length < length ) scratch = new byte[length];
		var data = scratch.AsSpan( 0, entry.Size );
		NexonArchive.ReadInto( archive, entry, data, scratch.AsSpan( entry.Size ) );
		if ( !data.StartsWith( "WAD3"u8 ) ) return false;
		int count = BinaryPrimitives.ReadInt32LittleEndian( data[4..] );
		int offset = BinaryPrimitives.ReadInt32LittleEndian( data[8..] );
		if ( offset < 12 || count < 0 || offset + count * 32L > data.Length ) return false;
		writer.Write( data[4..12] );
		writer.Write( data.Slice( offset, count * 32 ) );
		return true;
	}
}

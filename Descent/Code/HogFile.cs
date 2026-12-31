using System;
using System.Text;

namespace Descent;

/// <summary>
/// Reader for the Descent 1 / 2 HOG archive: "DHF" magic, then repeated
/// { char name[13]; int32 size; byte data[size] } records.
/// Source: Descent-master CFILE/CFILE.C (cfile_init_hogfile).
/// </summary>
internal sealed class HogFile
{
	internal readonly record struct Entry( long Offset, int Length );

	const int NameLength = 13;
	const int MaxEntries = 250; // CFILE.C MAX_HOGFILES
	readonly long _length;

	HogFile( long length ) => _length = length;

	internal Dictionary<string, Entry> Entries { get; } = new( StringComparer.OrdinalIgnoreCase );

	internal static bool HasHeader( Stream stream )
	{
		if ( !ReadMagic( stream ) ) return false;
		Span<byte> row = stackalloc byte[NameLength + 4];
		stream.ReadExactly( row );
		int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian( row[NameLength..] );
		return row[0] != 0 && size >= 0 && size <= stream.Length - stream.Position;
	}

	static bool ReadMagic( Stream stream )
	{
		if ( stream.Length < 3 + NameLength + 4 ) return false;
		Span<byte> magic = stackalloc byte[3];
		stream.ReadExactly( magic );
		return magic.SequenceEqual( "DHF"u8 );
	}

	internal static HogFile Read( Stream stream )
	{
		var hog = new HogFile( stream.Length );
		if ( !ReadMagic( stream ) )
			throw new InvalidDataException( "Not a Descent HOG file (missing DHF header)." );

		Span<byte> row = stackalloc byte[NameLength + 4];
		while ( stream.Position < stream.Length )
		{
			if ( stream.Length - stream.Position < row.Length || hog.Entries.Count >= MaxEntries )
				throw new InvalidDataException( "Truncated or oversized HOG directory" );
			stream.ReadExactly( row );
			int end = row[..NameLength].IndexOf( (byte)0 );
			var name = Encoding.ASCII.GetString( row[..(end < 0 ? NameLength : end)] );
			int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian( row[NameLength..] );
			if ( size < 0 || size > stream.Length - stream.Position || name.Length == 0
				|| !hog.Entries.TryAdd( name, new( stream.Position, size ) ) )
				throw new InvalidDataException( $"Invalid or duplicate HOG entry '{name}'" );
			stream.Position += size;
		}
		return hog;
	}

	internal byte[] ReadBytes( Stream stream, string name )
	{
		if ( !Entries.TryGetValue( name, out var entry ) ) return null;
		lock ( stream )
		{
			if ( stream.Length != _length ) throw new InvalidDataException( "HOG changed, remount required" );
			stream.Position = entry.Offset;
			var bytes = new byte[entry.Length];
			stream.ReadExactly( bytes );
			return bytes;
		}
	}
}

using System;

namespace FromSoftware;

/// <summary>
/// BND3, the container Dark Souls groups an object's or character's files in.
/// </summary>
static class Bnd3
{
	public readonly record struct Entry( string Name, long Offset, long Size );

	const int HeaderSize = 0x20;

	// Entries have an id, a name and a second size. Names are whole paths in the first one, and only the file's in the second.
	const byte PathFormat = 0x74, NameFormat = 0x54;

	/// <summary>Whole paths, without the second size.</summary>
	const byte ShortFormat = 0x70;

	public static bool IsBnd3( ArchiveData data ) => data.Length >= HeaderSize && data.Slice( 0, 4 ).SequenceEqual( "BND3"u8 );

	public static Entry[] Read( ArchiveData data )
	{
		if ( !IsBnd3( data ) )
			throw new InvalidDataException( "Not a BND3 archive" );

		var format = data.Byte( 0x0C );
		if ( format is not (PathFormat or NameFormat or ShortFormat) || data.Byte( 0x0D ) != 0 )
			throw new InvalidDataException( $"Unsupported BND3 format 0x{format:X2}" );

		var entrySize = format == ShortFormat ? 0x14 : 0x18;
		long count = data.UInt32( 0x10 );
		long headerEnd = data.UInt32( 0x14 );
		if ( headerEnd > data.Length || HeaderSize + count * entrySize > headerEnd )
			throw new InvalidDataException( $"Invalid BND3 header ({count} files)" );

		var entries = new Entry[count];
		for ( var i = 0; i < entries.Length; i++ )
		{
			var entry = HeaderSize + i * entrySize;
			long size = data.UInt32( entry + 0x04 );
			long offset = data.UInt32( entry + 0x08 );
			if ( offset + size > data.Length )
				throw new InvalidDataException( $"BND3 file {i} is outside the archive" );

			entries[i] = new Entry( data.String( data.UInt32( entry + 0x10 ), headerEnd ), offset, size );
		}

		return entries;
	}
}

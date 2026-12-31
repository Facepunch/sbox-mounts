using System;

namespace FromSoftware;

/// <summary>
/// BXF3, a BND3 split into a header file (bhd) and a data file (bdt).
/// </summary>
static class Bxf3
{
	const int HeaderSize = 0x20;
	const int EntrySize = 0x18;

	// The entries are the same. Names have a folder in the first one, and only Darkroot has the second.
	const byte PathFormat = 0x74, NameFormat = 0x54;

	public static Bnd3.Entry[] ReadHeader( ArchiveData header, long dataLength )
	{
		if ( header.Length < HeaderSize || !header.Slice( 0, 4 ).SequenceEqual( "BHF3"u8 ) || header.Byte( 0x0C ) is not (PathFormat or NameFormat) )
			throw new InvalidDataException( "Not a supported BXF3 header" );

		long count = header.UInt32( 0x10 );
		if ( HeaderSize + count * EntrySize > header.Length )
			throw new InvalidDataException( $"Invalid BXF3 header ({count} files)" );

		var entries = new Bnd3.Entry[count];
		for ( var i = 0; i < entries.Length; i++ )
		{
			var entry = HeaderSize + i * EntrySize;
			long size = header.UInt32( entry + 0x04 );
			long offset = header.UInt32( entry + 0x08 );
			if ( offset + size > dataLength )
				throw new InvalidDataException( $"BXF3 file {i} is outside the data file" );

			entries[i] = new Bnd3.Entry( header.String( header.UInt32( entry + 0x10 ), header.Length ), offset, size );
		}

		return entries;
	}
}

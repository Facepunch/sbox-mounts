using System;

namespace FromSoftware;

/// <summary>
/// TPF, a list of named DDS textures.
/// </summary>
static class Tpf
{
	/// <summary>A DDS file, located from the start of the data the TPF was read from.</summary>
	public readonly record struct Entry( string Name, long Offset, long Size );

	const int HeaderSize = 0x10;
	const int EntrySize = 0x14;

	public static bool IsTpf( ArchiveData data ) => data.Length >= HeaderSize && data.Slice( 0, 4 ).SequenceEqual( "TPF\0"u8 );

	/// <summary>
	/// Reads the TPF occupying the given range, which is the whole file unless it sits in an archive.
	/// </summary>
	public static Entry[] Read( ArchiveData data, long start, long length )
	{
		if ( length < HeaderSize || !data.Slice( start, 4 ).SequenceEqual( "TPF\0"u8 ) )
			throw new InvalidDataException( "Not a TPF" );

		// Platform 0 is PC, where every texture is a complete DDS file
		var platform = data.Byte( start + 0x0C );
		if ( platform != 0 )
			throw new InvalidDataException( $"Unsupported TPF platform {platform}" );

		long count = data.UInt32( start + 0x08 );
		if ( HeaderSize + count * EntrySize > length )
			throw new InvalidDataException( $"Invalid TPF header ({count} textures)" );

		// Names sit between the entries and the first texture
		var namesEnd = length;
		for ( var i = 0; i < count; i++ )
		{
			var entry = start + HeaderSize + i * EntrySize;
			long offset = data.UInt32( entry );
			long size = data.UInt32( entry + 0x04 );
			if ( offset + size > length )
				throw new InvalidDataException( $"TPF texture {i} is outside the file" );

			if ( size > 0 && offset < namesEnd ) namesEnd = offset;
		}

		var entries = new Entry[count];
		for ( var i = 0; i < entries.Length; i++ )
		{
			var entry = start + HeaderSize + i * EntrySize;
			long name = data.UInt32( entry + 0x0C );
			entries[i] = new Entry( data.String( start + name, start + namesEnd ), start + data.UInt32( entry ), data.UInt32( entry + 0x04 ) );
		}

		return entries;
	}
}

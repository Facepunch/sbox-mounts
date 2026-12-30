using System;
using System.IO;
using System.Text;

namespace REEngine;

/// <summary>
/// Offsets in the item formats refer to the start of the decompressed entry.
/// Keep the checks here so offsets in one asset can never refer to another.
/// </summary>
internal readonly struct AssetData( byte[] bytes )
{
	internal readonly byte[] Bytes = bytes;
	internal int Length => Bytes.Length;

	internal int Range( long offset, long size )
	{
		if ( offset < 0 || size < 0 || offset > Length - size )
			throw new InvalidDataException( "Invalid RE asset range" );

		return (int)offset;
	}

	internal byte Byte( int offset ) => Bytes[Range( offset, 1 )];
	internal int U16( int offset ) => BitConverter.ToUInt16( Bytes, Range( offset, 2 ) );
	internal int I32( int offset ) => BitConverter.ToInt32( Bytes, Range( offset, 4 ) );
	internal int Address( int offset, int length = 1 ) => Range( BitConverter.ToInt64( Bytes, Range( offset, 8 ) ), length );

	internal string Name( int field, bool wide = false, int origin = 0 )
	{
		int size = wide ? 2 : 1;
		int start = Range( (long)origin + Address( field, size ), size );
		int end = start;
		while ( end - start < 1024 )
		{
			if ( (wide ? U16( end ) : Byte( end )) == 0 )
				return (wide ? Encoding.Unicode : Encoding.UTF8).GetString( Bytes, start, end - start );

			end += size;
		}

		throw new InvalidDataException( "Unterminated RE asset name" );
	}
}

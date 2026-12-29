using System;
using System.IO;

namespace TheSims4.Dbpf;

/// <summary>EA RefPack decompression (DBPF internal compression, type 0xFFFF).
/// Bit layout ported from the s3pi algorithm as recorded in the reference Python package.py.</summary>
public static class RefPack
{
	public static byte[] Decompress( ReadOnlySpan<byte> data, int expectedSize )
	{
		if ( data.Length < 2 ) throw new InvalidDataException( "RefPack stream too short" );
		// Header (per s3pi/python Compression.uncompress): byte0 flags, byte1 skipped, then big-endian decompressed size.
		int headerBytes = data[0];
		int sizeBytes = ( ( headerBytes & 0x80 ) != 0 ? 4 : 3 ) * ( ( headerBytes & 0x01 ) != 0 ? 2 : 1 );
		if ( data.Length < 2 + sizeBytes ) throw new InvalidDataException( "RefPack header truncated" );
		int realSize = 0;
		for ( int i = 0; i < sizeBytes; i++ ) realSize = ( realSize << 8 ) | data[2 + i];
		if ( realSize != expectedSize )
			throw new InvalidDataException( $"RefPack size mismatch: header {realSize}, expected {expectedSize}" );

		var output = new byte[expectedSize];
		int src = 2 + sizeBytes;
		int dst = 0;
		while ( dst < expectedSize )
		{
			if ( src >= data.Length ) throw new InvalidDataException( "RefPack stream ended early" );
			int packing = data[src++];
			int literal = 0, copySize = 0, copyOffset = 0;
			if ( packing < 0x80 )
			{
				literal = packing & 0x03;
				copySize = ( ( packing >> 2 ) & 0x07 ) + 3;
				copyOffset = ( ( ( packing << 3 ) & 0x300 ) | data[src++] ) + 1;
			}
			else if ( packing < 0xC0 )
			{
				int b0 = data[src++], b1 = data[src++];
				literal = ( b0 >> 6 ) & 0x03;
				copySize = ( packing & 0x3F ) + 4;
				copyOffset = ( ( ( b0 << 8 ) & 0x3F00 ) | b1 ) + 1;
			}
			else if ( packing < 0xE0 )
			{
				int b0 = data[src++], b1 = data[src++], b2 = data[src++];
				literal = packing & 0x03;
				copySize = ( ( ( packing << 6 ) & 0x300 ) | b2 ) + 5;
				copyOffset = ( ( ( packing << 12 ) & 0x10000 ) | ( b0 << 8 ) | b1 ) + 1;
			}
			else if ( packing < 0xFC )
			{
				literal = ( ( packing & 0x1F ) + 1 ) << 2;
			}
			else
			{
				literal = packing & 0x03;
			}
			if ( literal > 0 )
			{
				if ( src + literal > data.Length || dst + literal > output.Length )
					throw new InvalidDataException( "RefPack literal overruns stream" );
				data.Slice( src, literal ).CopyTo( output.AsSpan( dst ) );
				src += literal;
				dst += literal;
			}
			if ( copySize > 0 )
			{
				if ( copyOffset < 1 || copyOffset > dst )
					throw new InvalidDataException( $"RefPack copy offset {copyOffset} beyond output {dst}" );
				for ( int i = 0; i < copySize; i++ )
				{
					if ( dst >= output.Length ) throw new InvalidDataException( "RefPack copy overruns output" );
					output[dst] = output[dst - copyOffset];
					dst++;
				}
			}
		}
		if ( dst != expectedSize ) throw new InvalidDataException( "RefPack output size mismatch" );
		return output;
	}
}

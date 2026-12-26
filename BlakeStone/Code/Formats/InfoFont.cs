using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;
namespace BlakeStone;

// VGAGRAPH chunk 3. Keep only the decoded proportional font after indexing.
internal sealed class InfoFont
{
	readonly byte[] raw;
	internal int Height { get; }

	internal InfoFont( byte[] nodes, byte[] offsets, byte[] data )
	{
		if ( nodes.Length < 1020 || offsets.Length < 12 ) throw new InvalidDataException( "Incomplete VGA font directory" );
		raw = Expand( nodes, offsets, data, 3 );
		if ( raw.Length < 770 ) throw new InvalidDataException( "Truncated font" );
		Height = ReadUInt16LittleEndian( raw );
		if ( Height is < 1 or > 32 ) throw new InvalidDataException( "Invalid glyph height" );
	}

	internal ReadOnlySpan<byte> Glyph( char ch )
	{
		if ( ch is < ' ' or > '~' ) return default;
		int width = raw[514 + ch];
		int start = ReadUInt16LittleEndian( raw.AsSpan( 2 + 2 * ch ) );
		if ( width is < 1 or > 32 || start + width * Height > raw.Length ) return default;
		return raw.AsSpan( start, width * Height );
	}

	internal int Width( char ch )
	{
		int size = Glyph( ch ).Length;
		return size == 0 ? Height : size / Height;
	}

	internal static byte[] Expand( byte[] nodes, byte[] offsets, byte[] data, int index )
	{
		int Offset( int n )
		{
			int i = n * 3;
			return offsets[i] | offsets[i + 1] << 8 | offsets[i + 2] << 16;
		}
		int start = Offset( index ), next = index + 1;
		while ( next < offsets.Length / 3 && Offset( next ) == 0xffffff ) next++;
		int end = next == offsets.Length / 3 ? data.Length : Offset( next );
		if ( start + 4 > end || end > data.Length ) throw new InvalidDataException( "Invalid VGA chunk" );
		int length = ReadInt32LittleEndian( data.AsSpan( start ) );
		if ( length <= 0 || length > 512 * 512 ) throw new InvalidDataException( "Invalid VGA length" );
		var raw = new byte[length];
		int node = 254, written = 0;
		for ( int i = start + 4; i < end && written < length; i++ )
			for ( int bit = 0; bit < 8 && written < length; bit++ )
			{
				if ( (uint)node > 254 ) throw new InvalidDataException( "Invalid VGA node" );
				int symbol = ReadUInt16LittleEndian( nodes.AsSpan( node * 4 + 2 * ((data[i] >> bit) & 1) ) );
				if ( symbol >= 256 ) node = symbol - 256;
				else { raw[written++] = (byte)symbol; node = 254; }
			}
		if ( written != length ) throw new InvalidDataException( "Truncated VGA image" );
		return raw;
	}
}

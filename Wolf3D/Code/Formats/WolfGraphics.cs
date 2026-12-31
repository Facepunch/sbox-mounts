using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;
namespace Wolf3D;

// cl_wolf3d_gfxdecoder, WL6 Mode Y pictures. Only expand the selected chunks.
internal sealed class WolfGraphics
{
	readonly byte[] nodes, offsets, data, dimensions;
	internal bool Spear { get; }
	internal WolfGraphics( byte[] dict, byte[] head, byte[] graph, bool spear = false )
	{
		Spear = spear;
		nodes = dict; offsets = head; data = graph;
		if ( nodes.Length < 1020 || offsets.Length < 149 * 3 ) throw new InvalidDataException( "Incomplete WL6 graphics" );
		dimensions = Expand( 0 );
	}
	int Offset( int index )
	{
		int i = index * 3;
		return offsets[i] | offsets[i + 1] << 8 | offsets[i + 2] << 16;
	}
	byte[] Expand( int index )
	{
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
	internal (int Width, int Height, byte[] Pixels) Picture( int number )
	{
		if ( Spear ) number = number == 86 ? 90 : number + 10;
		int i = (number - 3) * 4;
		if ( i < 0 || i + 4 > dimensions.Length ) throw new InvalidDataException( "Unknown VGA picture" );
		int w = ReadUInt16LittleEndian( dimensions.AsSpan( i ) ), h = ReadUInt16LittleEndian( dimensions.AsSpan( i + 2 ) );
		var planar = Expand( number );
		if ( w % 4 != 0 || w > 512 || h > 512 || w * h != planar.Length ) throw new InvalidDataException( "Invalid VGA dimensions" );
		var pixels = new byte[w * h];
		for ( int x = 0; x < pixels.Length; x++ ) pixels[x] = planar[(x % 4) * (w * h / 4) + x / 4];
		return (w, h, pixels);
	}
}

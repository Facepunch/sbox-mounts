using System;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Doom.Wad;

partial class MapData
{
	private sealed record Bsp( Vertex[] Vertices, Seg[] Segs, Subsector[] Subsectors, Node[] Nodes );

	internal int SectorAt( double x, double y )
	{
		var tree = bsp.Value;
		int child = tree.Nodes.Length == 0 ? Node.SubsectorFlag : tree.Nodes.Length - 1;
		for ( int steps = 0; (child & Node.SubsectorFlag) == 0; steps++ )
		{
			if ( (uint)child >= tree.Nodes.Length || steps >= tree.Nodes.Length ) return -1;
			var node = tree.Nodes[child];
			child = node.DX * (y - node.Y) < node.DY * (x - node.X) ? node.RightChild : node.LeftChild;
		}
		int leaf = child & ~Node.SubsectorFlag;
		if ( (uint)leaf >= tree.Subsectors.Length ) return -1;
		var sub = tree.Subsectors[leaf];
		if ( sub.SegCount == 0 || (uint)sub.FirstSeg >= tree.Segs.Length ) return -1;
		var seg = tree.Segs[sub.FirstSeg];
		if ( seg.Linedef >= Linedefs.Count ) return -1;
		var line = Linedefs[seg.Linedef];
		int side = seg.OppositeDirection ? line.LeftSidedef : line.RightSidedef;
		return side < Sidedefs.Count && Sidedefs[side].Sector < Sectors.Count ? Sidedefs[side].Sector : -1;
	}

	private Bsp ReadBsp()
	{
		if ( textMap is not null ) return new( textMap.Value.Vertices, [], [], [] );
		var vertices = Read( "VERTEXES", 4, ParseVertex );
		var data = Lumps.GetValueOrDefault( "NODES" )?.ReadAllBytes() ?? [];
		if ( data.AsSpan().StartsWith( "xNd4\0\0\0\0"u8 ) )
		{
			var segs = Read( "SEGS", 16, r => new Seg( I32( r, 0 ), I32( r, 4 ), U16( r, 10 ), I16( r, 12 ) != 0 ) );
			var leaves = Read( "SSECTORS", 6, r => new Subsector( U16( r, 0 ), I32( r, 2 ) ) );
			foreach ( var seg in segs )
				if ( (uint)seg.StartVertex >= vertices.Length || (uint)seg.EndVertex >= vertices.Length ) throw new InvalidDataException( "Invalid BSP seg vertex." );
			foreach ( var leaf in leaves )
				if ( leaf.FirstSeg < 0 || leaf.FirstSeg > segs.Length - leaf.SegCount ) throw new InvalidDataException( "Invalid BSP subsector range." );
			return new( vertices, segs, leaves, ReadWideNodes( data.AsSpan( 8 ), leaves.Length ) );
		}
		if ( data.AsSpan().StartsWith( "XNOD"u8 ) ) return ReadExtendedBsp( data.AsSpan( 4 ), vertices );
		if ( data.AsSpan().StartsWith( "ZNOD"u8 ) )
		{
			if ( data.Length < 10 || (data[4] & 15) != 8 || data[4] >> 4 > 7 || (data[5] & 32) != 0
				|| BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( 4 ) ) % 31 != 0 ) throw new InvalidDataException( "Invalid BSP zlib header." );
			using var source = new MemoryStream( data, 6, data.Length - 10, false );
			using var stream = new DeflateStream( source, CompressionMode.Decompress );
			using var output = new MemoryStream();
			var buffer = new byte[4096];
			uint a = 1, b = 0;
			int read;
			while ( (read = stream.Read( buffer )) > 0 )
			{
				if ( output.Length + read > 128 * 1024 * 1024 ) throw new InvalidDataException( "Expanded BSP exceeds 128 MiB." );
				foreach ( byte value in buffer.AsSpan( 0, read ) ) { a += value; b += a; }
				a %= 65521;
				b %= 65521;
				output.Write( buffer, 0, read );
			}
			if ( ((b << 16) | a) != BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( data.Length - 4 ) ) )
				throw new InvalidDataException( "Invalid BSP zlib checksum." );
			return ReadExtendedBsp( output.GetBuffer().AsSpan( 0, (int)output.Length ), vertices );
		}

		static int Child( ushort value ) => (value & 0x8000) == 0 ? value : (value & 0x7fff) | Node.SubsectorFlag;
		return new( vertices, Read( "SEGS", 12, ParseSeg, true ), Read( "SSECTORS", 4, ParseSubsector, true ),
			Records( data, 28, r => ParseNode( r, Child( U16( r, 24 ) ), Child( U16( r, 26 ) ) ) ) );
	}

	private static Bsp ReadExtendedBsp( ReadOnlySpan<byte> data, Vertex[] vertices )
	{
		static int Count( ref ReadOnlySpan<byte> bytes )
		{
			if ( bytes.Length < 4 || I32( bytes, 0 ) < 0 ) throw new InvalidDataException( "Invalid extended BSP count." );
			int count = I32( bytes, 0 );
			bytes = bytes[4..];
			return count;
		}

		static ReadOnlySpan<byte> Table( ref ReadOnlySpan<byte> bytes, int stride )
		{
			int count = Count( ref bytes );
			if ( count > bytes.Length / stride ) throw new InvalidDataException( "Truncated extended BSP table." );
			var table = bytes[..(count * stride)];
			bytes = bytes[table.Length..];
			return table;
		}

		int original = Count( ref data );
		if ( original != vertices.Length ) throw new InvalidDataException( "Extended BSP vertex count does not match VERTEXES." );
		var extra = Table( ref data, 8 );
		Array.Resize( ref vertices, checked(original + extra.Length / 8) );
		for ( int i = 0; i < extra.Length; i += 8 )
			vertices[original + i / 8] = new( I32( extra, i ) / 65536f, I32( extra, i + 4 ) / 65536f );

		int total = 0;
		var leaves = Records( Table( ref data, 4 ), 4, r =>
		{
			int count = I32( r, 0 );
			if ( count < 0 || count > int.MaxValue - total ) throw new InvalidDataException( "Invalid subsector size." );
			var leaf = new Subsector( count, total );
			total += count;
			return leaf;
		} );
		var segData = Table( ref data, 11 );
		if ( total != segData.Length / 11 ) throw new InvalidDataException( "Extended BSP subsectors do not cover the segs." );
		var segs = Records( segData, 11, r =>
		{
			int start = I32( r, 0 ), end = I32( r, 4 );
			if ( (uint)start >= vertices.Length || (uint)end >= vertices.Length ) throw new InvalidDataException( "Invalid BSP seg vertex." );
			return new Seg( start, end, U16( r, 8 ), r[10] != 0 );
		} );
		var nodeData = Table( ref data, 32 );
		return new( vertices, segs, leaves, ReadWideNodes( nodeData, leaves.Length ) );
	}

	private static Node[] ReadWideNodes( ReadOnlySpan<byte> nodeData, int leafCount )
	{
		if ( nodeData.Length % 32 != 0 ) throw new InvalidDataException( "Truncated BSP node." );
		var nodes = new Node[nodeData.Length / 32];
		for ( int i = 0; i < nodes.Length; i++ )
		{
			var row = nodeData.Slice( i * 32, 32 );
			int right = I32( row, 24 ), left = I32( row, 28 );
			if ( !ValidChild( right, i ) || !ValidChild( left, i ) ) throw new InvalidDataException( "Invalid extended BSP child." );
			nodes[i] = ParseNode( row, right, left );
		}
		return nodes;

		bool ValidChild( int child, int parent ) => child < 0 ? (child & ~Node.SubsectorFlag) < leafCount : child < parent;
	}

	private static int I32( ReadOnlySpan<byte> bytes, int at ) => BinaryPrimitives.ReadInt32LittleEndian( bytes[at..] );
}

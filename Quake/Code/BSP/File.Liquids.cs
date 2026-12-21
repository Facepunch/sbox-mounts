using System;
using System.Buffers.Binary;

namespace Quake.BSP;

internal partial class File
{
	internal LiquidMap.Node[] LiquidNodes { get; private set; } = [];
	internal int LiquidRoot { get; private set; } = -1;

	internal readonly record struct Branch( int Plane, int Front, int Back, int FirstFace, int FaceCount );
	internal Branch[] Branches { get; private set; } = [];

	private void ReadLiquids( Stream stream )
	{
		int leafSize = Header.Version switch { 29 => 28, Bsp2Magic => 44, _ => 32 };
		int nodeSize = Header.Version switch { 29 => 24, Bsp2Magic => 44, _ => 32 };
		int leafCount = Header.Leafs.Count( leafSize );
		int nodeCount = Header.Nodes.Count( nodeSize );
		var leaves = ReadBytes( stream, Header.Leafs );
		bool wet = false;
		for ( int i = 0; i + leafSize <= leaves.Length; i += leafSize )
		{
			if ( BinaryPrimitives.ReadInt32LittleEndian( leaves.AsSpan( i ) ) is -3 or -4 or -5 ) { wet = true; break; }
		}
		var nodes = ReadBytes( stream, Header.Nodes );
		bool classic = Header.Version == 29;
		Branches = new Branch[nodeCount];
		for ( int i = 0; i < Branches.Length; i++ )
		{
			var n = nodes.AsSpan( i * nodeSize, nodeSize );
			int Child( ReadOnlySpan<byte> bytes ) => classic ? BinaryPrimitives.ReadInt16LittleEndian( bytes ) : BinaryPrimitives.ReadInt32LittleEndian( bytes );
			int Face( ReadOnlySpan<byte> bytes ) => classic ? BinaryPrimitives.ReadUInt16LittleEndian( bytes ) : BinaryPrimitives.ReadInt32LittleEndian( bytes );
			Branches[i] = new( BinaryPrimitives.ReadInt32LittleEndian( n ), Child( n[4..] ), Child( n[(classic ? 6 : 8)..] ),
				Face( n[(nodeSize - (classic ? 4 : 8))..] ), Face( n[(nodeSize - (classic ? 2 : 4))..] ) );
		}
		if ( !wet ) return;

		var tree = new List<LiquidMap.Node>();
		var visited = new int[nodeCount];
		Array.Fill( visited, int.MinValue );
		int Visit( int index, int depth )
		{
			if ( index < 0 )
			{
				if ( ~index >= leafCount ) return -1;
				var contents = BinaryPrimitives.ReadInt32LittleEndian( leaves.AsSpan( ~index * leafSize ) );
				return contents is -3 or -4 or -5 ? contents : -1;
			}
			if ( index >= visited.Length || depth > 512 ) return -1;
			if ( visited[index] != int.MinValue ) return visited[index];
			visited[index] = -1;
			var node = Branches[index];
			var plane = node.Plane;
			if ( (uint)plane >= Planes.Length ) return -1;
			int front = Visit( node.Front, depth + 1 );
			int back = Visit( node.Back, depth + 1 );
			if ( front == back ) return visited[index] = front;
			tree.Add( new( Planes[plane].Normal, Planes[plane].Distance, front, back ) );
			return visited[index] = tree.Count - 1;
		}

		LiquidRoot = Visit( (int)Models[0].HeadNode0, 0 );
		LiquidNodes = tree.ToArray();
	}
}

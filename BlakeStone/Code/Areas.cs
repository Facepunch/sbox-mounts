using System;
using System.Linq;

namespace BlakeStone;

// A host map keeps its untouched geometry for wall orientation. Only a moving
// wall needs a separate mutable plane, and only after its first reservation.
internal sealed class Areas( Level map )
{
	ushort[] simulation;
	readonly int[] edges = new int[45 * 45];
	internal Level Map => map;
	internal readonly record struct Snapshot( ushort[] Tiles, int[] Edges );
	internal Snapshot Save() => new( simulation?.ToArray(), edges.ToArray() );
	internal void Restore( Snapshot state )
	{
		simulation = state.Tiles;
		state.Edges.CopyTo( edges, 0 );
	}
	internal int Original( int x, int y ) => Level.GetCell( map.Geometry, x, y ) ?? 0;
	internal int Tile( int x, int y ) => simulation == null ? Original( x, y ) : Level.GetCell( simulation, x, y ) ?? 0;
	internal void Set( int x, int y, int value )
	{
		simulation ??= map.Geometry.ToArray();
		simulation[y * 64 + 63 - x] = (ushort)value;
	}

	static bool Wall( int cell ) => cell is >= 1 and <= 105;
	static bool Valid( int cell ) => cell > 108 && cell is not (157 or 158 or 159 or 160 or 162);

	internal int Number( int x, int y, out bool hidden )
	{
		hidden = false;
		if ( (uint)x >= 64 || (uint)y >= 64 ) return -1;
		int raw = Tile( x, y );
		if ( Wall( raw ) && raw < 88 && raw is not (79 or 80) ) return -1;
		if ( !Valid( raw ) )
		{
			ReadOnlySpan<(int X, int Y)> adjacent = [(0, -1), (0, 1), (1, 0), (-1, 0), (1, -1), (-1, 1), (1, 1), (-1, -1)];
			raw = 108;
			foreach ( var offset in adjacent )
			{
				int n = Tile( x + offset.X, y + offset.Y );
				if ( !Valid( n ) ) continue;
				raw = n;
				break;
			}
		}
		hidden = raw >= 162;
		return raw - (hidden ? 162 : 108);
	}

	internal void Transform( int x, int y, int change )
	{
		bool across = Wall( Original( x, y - 1 ) ) && Wall( Original( x, y + 1 ) );
		int dx = across ? 1 : 0, dy = 1 - dx;
		int a = Number( x + dx, y + dy, out _ ), b = Number( x - dx, y - dy, out _ );
		if ( (uint)a >= 45 || (uint)b >= 45 ) return;
		edges[45 * a + b] += change;
		edges[45 * b + a] += change;
	}

	internal ulong Reachable( int area )
	{
		if ( (uint)area >= 45 ) return 0;
		Span<int> stack = stackalloc int[45];
		stack[0] = area;
		int count = 1;
		ulong reached = 1UL << area;
		while ( count > 0 )
		{
			int current = stack[--count];
			for ( int i = 0; i < 45; i++ )
			{
				ulong flag = 1UL << i;
				if ( (reached & flag) != 0 || edges[current * 45 + i] == 0 ) continue;
				reached |= flag;
				stack[count++] = i;
			}
		}
		return reached;
	}
}

using System;
using System.Collections.Generic;

namespace Wolf3D;

internal sealed partial class DosWorld
{
	// sv_wolf3d_pathfinding.FindPath. Shared synchronous work space, allocated
	// only on first lost sight. Actors own their route in reverse traversal order.
	sealed class Search
	{
		internal readonly int[] Cost = new int[4096], Parent = new int[4096];
		internal readonly bool[] Busy = new bool[4096];
		internal readonly PriorityQueue<int, (int, int)> Open = new();
	}
	Search search;

	internal bool FindPath( Actor mover, int goal, List<int> route )
	{
		route.Clear();
		if ( (uint)goal >= 4096 || Wall( goal ) || ClassicMap.Solid( Map[goal + 4096], Spear ) ) return false;
		int start = mover.Tile;
		if ( start == goal ) return true;
		var s = search ??= new();
		Array.Fill( s.Cost, int.MaxValue );
		Array.Clear( s.Busy );
		foreach ( var a in Actors )
			if ( a != mover && a.Health > 0 ) s.Busy[Cell( a.X >> 16, a.Y >> 16 )] = true;
		s.Open.Clear();
		// The Lua TileKey orders reflected world X first, then Y.
		int Distance( int i ) => Math.Abs( i % 64 - goal % 64 ) + Math.Abs( i / 64 - goal / 64 );
		static int Key( int i ) => (63 - i % 64) * 64 + i / 64;
		s.Cost[start] = 0;
		s.Open.Enqueue( start, (Distance( start ), Key( start )) );
		int visited = 0;
		while ( s.Open.TryDequeue( out int cell, out var priority ) )
		{
			if ( priority.Item1 != s.Cost[cell] + Distance( cell ) ) continue;
			if ( ++visited > 2000 ) break;
			if ( cell == goal )
			{
				for ( int i = goal; i != start; i = s.Parent[i] ) route.Add( i );
				return true;
			}
			void Visit( int i )
			{
				if ( Wall( i ) || ClassicMap.Solid( Map[i + 4096], Spear ) ) return;
				int cost = s.Cost[cell] + 1 + (i != goal && s.Busy[i] ? 6 : 0);
				if ( cost >= s.Cost[i] ) return;
				s.Parent[i] = cell;
				s.Cost[i] = cost;
				s.Open.Enqueue( i, (cost + Distance( i ), Key( i )) );
			}
			int x = cell % 64, y = cell / 64;
			Visit( Cell( x - 1, y ) ); Visit( Cell( x + 1, y ) ); Visit( Cell( x, y + 1 ) ); Visit( Cell( x, y - 1 ) );
		}
		return false;
	}
}

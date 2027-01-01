using System;
using System.Collections.Generic;

namespace BlakeStone;

// Scratch for one synchronous host FindPath. Cell IDs are x-major so the
// Lua TileKey tie break is preserved independently of the map array order.
internal sealed class TileSearch
{
	readonly int[] cost = new int[4096], score = new int[4096], parent = new int[4096];
	readonly int[] heap = new int[4097], index = new int[4096];
	readonly bool[] occupied = new bool[4096];
	int count;

	internal void Reset()
	{
		Array.Clear( occupied );
		Array.Clear( index );
		Array.Fill( cost, int.MaxValue );
		count = 0;
	}

	internal void Occupy( int x, int y )
	{
		if ( (uint)x < 64 && (uint)y < 64 ) occupied[x * 64 + y] = true;
	}

	bool Less( int a, int b ) => score[a] < score[b] || score[a] == score[b] && a < b;

	void Set( int i, int key )
	{
		heap[i] = key;
		index[key] = i;
	}

	void Update( int key )
	{
		int i = index[key] == 0 ? ++count : index[key];
		while ( i > 1 && Less( key, heap[i / 2] ) )
		{
			Set( i, heap[i / 2] );
			i /= 2;
		}
		Set( i, key );
	}

	int Pop()
	{
		int key = heap[1], last = heap[count--], i = 1;
		index[key] = 0;
		while ( i * 2 <= count )
		{
			int child = i * 2;
			if ( child < count && Less( heap[child + 1], heap[child] ) ) child++;
			if ( !Less( heap[child], last ) ) break;
			Set( i, heap[child] );
			i = child;
		}
		if ( count > 0 ) Set( i, last );
		return key;
	}

	internal bool Find( int sx, int sy, int gx, int gy, Func<int, int, bool> walkable, List<int> route )
	{
		route.Clear();
		if ( (uint)sx >= 64 || (uint)sy >= 64 || (uint)gx >= 64 || (uint)gy >= 64 || !walkable( gx, gy ) ) return false;
		int start = sx * 64 + sy, goal = gx * 64 + gy;
		cost[start] = 0;
		score[start] = Math.Abs( gx - sx ) + Math.Abs( gy - sy );
		Update( start );
		for ( int visited = 0; count > 0 && visited < 2000; visited++ )
		{
			int current = Pop();
			if ( current == goal )
			{
				for ( int i = goal; i != start; i = parent[i] ) route.Add( i );
				route.Reverse();
				return true;
			}
			int x = current / 64, y = current % 64;
			Check( x + 1, y );
			Check( x - 1, y );
			Check( x, y + 1 );
			Check( x, y - 1 );

			void Check( int a, int b )
			{
				if ( (uint)a >= 64 || (uint)b >= 64 || !walkable( a, b ) ) return;
				int key = a * 64 + b;
				int next = cost[current] + (key != goal && occupied[key] ? 7 : 1);
				if ( next >= cost[key] ) return;
				parent[key] = current;
				cost[key] = next;
				score[key] = next + Math.Abs( gx - a ) + Math.Abs( gy - b );
				Update( key );
			}
		}
		return false;
	}
}

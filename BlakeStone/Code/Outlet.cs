using System;
using System.Collections.Generic;

namespace BlakeStone;

internal sealed class Outlet( int x, int y, int icon )
{
	internal readonly int X = x, Y = y, Icon = icon;
	internal int Delay, Active;

	internal static List<Outlet> Scan( Level map )
	{
		List<Outlet> rows = [];
		for ( int y = 0; y < 64; y++ )
			for ( int x = 63; x >= 0; x-- )
				if ( Level.GetCell( map.Geometry, x, y ) == 24 )
					rows.Add( new( x, y, Level.GetCell( map.Entities, x, y ) ?? 0 ) );
		return rows;
	}

	internal void Reset( Func<int, int> roll ) => Delay = (Icon & 0xff00) == 0xfa00 ? 60 * (Icon & 255) : 480 + roll( 1320 );

	internal bool Due( int elapsed, int skill )
	{
		if ( Active > skill ) return false;
		if ( Delay <= elapsed ) { Delay = 1; return true; }
		Delay -= elapsed;
		return false;
	}

	internal int Candidate( Areas areas, ulong reached )
	{
		ReadOnlySpan<(int, int)> offsets = [(0, -1), (0, 1), (1, 0), (-1, 0)];
		foreach ( var (dx, dy) in offsets )
		{
			int x = X + dx, y = Y + dy;
			if ( (uint)x >= 64 || (uint)y >= 64 ) continue;
			int area = areas.Number( x, y, out _ );
			if ( (uint)area < 45 && (reached & 1UL << area) != 0 ) return y * 64 + x;
		}
		return -1;
	}

	internal static bool WrongWay( float yaw, float dx, float dy )
	{
		int dir = (int)Math.Floor( ((yaw % 360 + 360) % 360 + 22) / 45 ) % 8;
		return dir == 0 && dx < 0 || dir == 2 && dy < 0 || dir == 4 && dx > 0 || dir == 6 && dy > 0;
	}
}

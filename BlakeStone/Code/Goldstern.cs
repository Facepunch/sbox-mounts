using System;
using System.Collections.Generic;

namespace BlakeStone;

internal sealed class Goldstern
{
	internal readonly List<int> Sites = [];
	readonly bool ninth;
	internal int Last = -1;
	internal bool Locked, Appeared;
	internal double Until = double.PositiveInfinity;
	double nextCheck;

	internal Goldstern( Level level, int slot, double now, Func<int, int> roll )
	{
		ninth = slot % 15 == 9;
		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
				if ( Level.GetCell( level.Entities, x, y ) == 124 ) Sites.Add( y * 64 + x );
		if ( Sites.Count != 0 ) Until = now + Wait( roll );
	}

	static double Repeat( Func<int, int> roll ) => (1800 + roll( 12600 )) / 70d;
	double Wait( Func<int, int> roll ) => ninth ? 60d / 70 : Appeared ? Repeat( roll ) : (300 + roll( 600 )) / 70d;

	internal int Poll( double now, Func<int, bool> visible, Func<int, bool> close, Func<int, int> roll )
	{
		if ( now < nextCheck ) return -1;
		nextCheck = now + .5;
		if ( now < Until ) return -1;
		if ( Locked ) return close( Last ) ? -1 : Last;
		foreach ( int cell in Sites )
		{
			if ( Sites.Count > 1 && cell == Last || !visible( cell ) ) continue;
			Last = cell;
			Locked = true;
			Until = now + Wait( roll );
			break;
		}
		return -1;
	}

	internal void Spawned()
	{
		Appeared = true;
		Until = double.PositiveInfinity;
	}

	internal void Killed( double now, Func<int, int> roll )
	{
		Locked = false;
		Until = now + Repeat( roll );
	}
}

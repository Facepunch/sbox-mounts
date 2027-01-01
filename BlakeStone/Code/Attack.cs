using System;

namespace BlakeStone;

// weapon_wolf3d_base. Each weapon retains its own auto-charge wait across holsters.
internal sealed class Attack( int rank )
{
	internal int Frame { get; private set; }
	internal double Due { get; private set; }
	internal double Ready { get; private set; }
	internal int Cost => rank switch { 0 => 0, 4 => 4, _ => 1 };

	internal void Deploy( double now )
	{
		Frame = 0;
		Due = now + .2;
	}

	internal void Press( double now, int charge )
	{
		if ( Frame != 0 || charge < Cost || now < Due || now < Ready ) return;
		Frame = 1;
		Due = now + 6d / 70;
	}

	// Think advances at most one row, accumulating against the previous deadline.
	internal bool Advance( double now, bool down, ref int charge )
	{
		if ( Frame == 0 || now < Due ) return false;
		if ( Frame == 4 )
		{
			Frame = 0;
			Due = now;
			return false;
		}
		bool fire = Frame == 2 && charge >= Cost;
		if ( fire )
		{
			charge -= Cost;
			if ( rank == 0 ) Ready = now + 50d / 70;
		}
		int ticks = Frame == 3 ? rank switch { 2 => 5, 3 => 3, _ => 6 } : 6;
		if ( Frame == 3 && rank >= 2 && down && charge >= Cost ) Frame -= 2;
		Frame++;
		Due += ticks / 70d;
		return fire;
	}

	internal static int? Damage( int distance, int roll, Func<int> next )
	{
		if ( distance < 2 ) return roll / 2;
		if ( distance < 4 ) return roll / 4;
		return roll / 12 >= distance ? next() / 4 : null;
	}
}

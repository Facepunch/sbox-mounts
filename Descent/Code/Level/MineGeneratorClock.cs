using System;

namespace Descent;

// DESCENTR.EXE rand(), state at DGROUP:AF60 (initial value 1).
// One stream per game, including draws made by other stations.
internal sealed class MineRandom
{
	internal uint State = 1;
	internal readonly Func<int> Roll;
	internal MineRandom() => Roll = Next;
	internal int Next()
	{
		State = unchecked(State * 1103515245u + 12345u);
		return (int)(State >> 16) & 32767;
	}
}

// FUELCEN.C trigger_matcen and robotmaker_proc. Timer and life are 16.16.
// A nonzero Flag survives deactivation, including expiry during the flash.
internal struct MineGeneratorClock
{
	const int One = 65536;
	internal int Lives, Life, Capacity, Timer;
	internal bool Morphing;
	internal bool Enabled => Life > 0;

	internal bool Trigger( int difficulty )
	{
		if ( Enabled || Lives == 0 ) return false;
		Lives--;
		Timer = 1000 * One;
		Capacity = difficulty + 3;
		Life = (30 - 2 * difficulty) * One;
		return true;
	}

	// The original still processes the tick that turns Enabled off.
	internal bool Advance( uint mask, int extra )
	{
		if ( !Enabled ) return false;
		Life -= MineClock.Frame;
		if ( Capacity <= 0 || mask == 0 || extra >= 15 ) return false;
		Timer += MineClock.Frame;
		return true;
	}

	internal static int Delay( bool multiplayer, int distance, Func<int> random )
	{
		if ( multiplayer ) return 5 * One;
		int delay = distance / 64 + random() * 2 + 2 * One;
		if ( delay > 5 * One ) delay = 5 * One + random();
		if ( delay < 2 * One ) delay = 3 * One / 2 + random() * 2;
		return delay;
	}

	internal bool CanStart( int difficulty, int live )
	{
		if ( live <= difficulty + 3 ) return true;
		Timer /= 2;
		return false;
	}

	internal void Flash()
	{
		Morphing = true;
		Timer = 0;
	}

	internal int Finish( int clipTime, uint mask, Func<int> random )
	{
		if ( !Morphing || Timer <= clipTime / 2 ) return -1;
		Capacity--;
		Morphing = false;
		Timer = 0;
		int count = 0;
		for ( uint bits = mask; bits != 0; bits >>= 1 ) count += (int)(bits & 1);
		int choice = count > 1 ? (random() * count) >> 15 : 0;
		for ( int id = 0; mask != 0; mask >>= 1, id++ )
			if ( (mask & 1) != 0 && choice-- == 0 ) return id;
		throw new InvalidOperationException( "Generator has no selectable robot" );
	}
}

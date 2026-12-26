using System;

namespace BlakeStone;

internal static class Turret
{
	internal static bool InArc( int distance, double delta ) =>
		distance is > 0 and < 15 && Math.Abs( delta % 360 ) is < 22.5 or > 337.5;

	internal static bool StartsBurst( int distance, int first, int second ) => first < second / distance;

	internal static int Turn( ref double remaining, double dt, int yaw )
	{
		remaining -= dt * 70;
		if ( remaining > 0 ) return yaw;
		remaining = 30;
		return (yaw + 45) % 360;
	}

	// npc_base DoAttackPrimary uses a second random byte only after a hit.
	internal static int Hitscan( int distance, bool better, bool running, bool baby, Func<int> roll )
	{
		if ( better ) distance = distance * 2 / 3;
		if ( roll() >= (running ? 160 : 256) - distance * 16 ) return 0;
		int damage = roll() >> (distance < 2 ? 2 : distance < 4 ? 3 : 4);
		return baby ? damage >> 2 : damage;
	}
}

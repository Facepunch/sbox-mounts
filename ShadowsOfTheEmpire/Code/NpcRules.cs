namespace ShadowsOfTheEmpire;

internal static class NpcRules
{
	// 4A3AF1. Classes 3 and 4 also test distance against 4C9468.
	internal static bool Heard( bool palace, float squaredDistance, float eventRadiusSquared ) =>
		squaredDistance < eventRadiusSquared || palace && squaredDistance < 90000;

	// 4A1056..4A112D. Return the side to fire, or zero on the intervening update.
	internal static int AssassinShot( ref int remaining, float frame )
	{
		if ( frame >= 10 ) { remaining = 0; return 0; }
		if ( remaining == 0 ) { remaining = 2; return 1; }
		return --remaining == 0 ? -1 : 0;
	}

	internal static float Threat( bool human, bool beast, bool humanProvoked, bool troopProvoked ) =>
		beast ? humanProvoked || troopProvoked ? 200 : 1.5f :
		(human ? humanProvoked : troopProvoked) ? .1f : 1;
}

// Each actor owns its remainder. Only update-count decisions use this clock.
internal struct NpcClock
{
	double remainder;
	internal int Steps( float dt )
	{
		remainder += dt;
		int steps = (int)(remainder / .02f);
		remainder -= steps * (double).02f;
		return steps;
	}
}

namespace ShadowsOfTheEmpire;

internal static class WalkerGait
{
	// Phase is zero-based. The last key closes the loop at the first key.
	internal static float Step( float phase, float amount, int period, bool reverse )
	{
		float next = (phase + (reverse ? -amount : amount)) % period;
		if ( next < 0 ) next += period;
		return next >= period ? 0 : next;
	}
}

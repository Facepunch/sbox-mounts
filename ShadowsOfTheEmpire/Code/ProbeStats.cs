namespace ShadowsOfTheEmpire;

// DATA03 PRBT wake 43D02C, fire 43BF54. DATA30 uses a different event path.
// Menu and campaign share PC stats. Conversion belongs to the struck craft.
internal readonly record struct ProbeStats( float Health, float Bolt )
{
	internal static ProbeStats Hoth( int difficulty )
	{
		return new( (difficulty switch { 1 => 10, 3 => 50, _ => 30 }),
			(1 + 2 * (difficulty - 1)) );
	}

	internal float Plow( float fraction ) => 2 * Health * fraction;

	// PC 43C3EF starts each half-cycle at +/-1, changing by 1/7.
	// Reconstruct from phase to avoid accumulating drift across cycles.
	internal static float MenuHoverStep( int phase ) =>
		.2f * (phase > 14 ? phase - 21 : 7 - phase) / 7;

	// 6EFB68, nine delays before the next attack.
	internal static float Delay( int index ) => index switch
	{
		0 or 5 => .4f, 1 => .1f, 2 or 8 => .3f, 3 => .25f,
		4 => .15f, 6 or 7 => .2f, _ => throw new System.ArgumentOutOfRangeException()
	};
}

namespace UnrealEngine2.Postal2;

internal static class Units
{
	internal const float InchesPerUnit = 100f / (80f * 2.54f);
	// KAddImpulse scales gameplay momentum by 0.01 after converting length.
	// With impulses in gameplay units, one Karma mass unit therefore carries 100 units of mass.
	internal const float GameplayMassPerKarmaMass = 100f;
}

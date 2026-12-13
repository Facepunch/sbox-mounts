namespace UnrealEngine2.KillingFloor;

/// <summary>
/// Killing Floor world scale: 0.68 inches per Unreal unit, so the world is the same size around the player as in KF.
/// A KF player's eye is 94 units above its feet (KFHumanPawn: CollisionHeight 50 plus BaseEyeHeight 44), and an s&amp;box
/// player's is 64 inches. Zeds are drawn larger again by their own <c>DrawScale</c> (1.05 to 1.4), as in KF (see
/// <c>KfNpcPrefab.DrawScale</c>).
/// <para>
/// Everything converts through this constant (models, speeds, projectile speeds and radii, weapon ranges). Code that
/// needs a distance writes it in Unreal units and converts with <see cref="Inches"/>.
/// </para>
/// </summary>
internal static class Units
{
	internal const float InchesPerUnit = 0.68f;

	/// <summary>Unreal units to inches.</summary>
	internal static float Inches( float unrealUnits ) => unrealUnits * InchesPerUnit;
}

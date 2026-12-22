namespace Respawn;

internal static class DamageForce
{
	[ConVar( "r5_phys_pushscale", ConVarFlags.Server | ConVarFlags.Replicated, Min = 0, Help = "Multiplier for mounted Source weapon and NPC damage impulses." )]
	public static float PushScale { get; set; } = 1f;

	internal static float FromDamage( float damage ) => damage * ImpulsePerDamage * PushScale;

	/// <summary>One point of base damage imparts a speed change of 4 units/s to a 75 kg body.</summary>
	internal const float ImpulsePerDamage = 75 * 4;
}

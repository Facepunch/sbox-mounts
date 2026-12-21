using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Scythe : WindupMeleeWeapon
{
	protected override ThrownMeleeWeapon CreateProjectile( GameObject projectile ) => projectile.AddComponent<ThrownScythe>();

	protected override void ApplyHit( SceneTraceResult hit ) => ApplyMeleeHit( hit, "slash" );
}

using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Sledge : WindupMeleeWeapon
{
	protected override ThrownMeleeWeapon CreateProjectile( GameObject projectile ) => projectile.AddComponent<ThrownSledge>();
}

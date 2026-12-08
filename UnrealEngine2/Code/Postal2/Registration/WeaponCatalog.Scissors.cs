using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	void RegisterScissorsProjectile( MountContext context, string key, (string Bounce, string Stick, string Smoke) effects, string[] wake )
	{
		var unit = Units.InchesPerUnit;
		var flight = new ThrownScissors.FlightSettings( Inherited( key, e => e.ProjectileSpeed ).Value * unit,
			Inherited( key, e => e.ProjectileMaxSpeed ).Value * unit, Inherited( key, e => e.TossZ ).Value * unit,
			Inherited( key, e => e.Acceleration ).Value * unit, Inherited( key, e => e.ProjectileRadius ).Value * unit,
			Inherited( key, e => e.BounceLimit ).Value, Inherited( key, e => e.LifeSpan ).Value );
		context.Add( ResourceType.PrefabFile, $"entities/projectiles/{key}.prefab", new ScissorsProjectilePrefab(
			Inherited( key, e => e.Model ), flight, Inherited( key, e => e.ProjectileDamage ).Value,
			Inherited( key, e => e.MultiplayerDamage ).Value, Inherited( key, e => e.MomentumTransfer ).Value * unit,
			Inherited( key, e => e.WallHit ), Inherited( key, e => e.BodyHit ), classes["FX/SparkHitScissors"].ImpactSound, effects, wake,
			Inherited( "Inventory/ScissorsPickupSingle", e => e.ProjectileRadius ).Value * unit, Inherited( "Inventory/ScissorsPickupSingle", e => e.AmmoGiveCount ).Value ) );
	}
}

using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	CanisterLauncherSetup RegisterPlagueLauncher( MountContext context, WeaponAssets assets, string mesh, string graph, string ammo, string pickup, float idle, float draw )
	{
		const string key = "Inventory/PlagueWeapon", primary = "Inventory/PlagueProjectile", alternate = "Inventory/PlagueBounceProjectile";
		const string blast = "effects/FX/PlagueExplosion.prefab";
		var trail = assets.RegisterSpriteEffect( context, "FX/RocketPlagueTrail", true );
		var motor = assets.RegisterWeaponSound( context, Inherited( primary, e => e.FlightSound ), true );
		var model = Inherited( primary, e => e.Model );
		float unit = Units.InchesPerUnit, radius = classes[primary].ProjectileRadius.Value * unit;
		string main = $"entities/projectiles/{primary}.prefab", alt = $"entities/projectiles/{alternate}.prefab";
		context.Add( ResourceType.PrefabFile, main, new RocketPrefab( model, radius, Flight( primary ), blast, null, motor, null, trail, null, null ) );
		context.Add( ResourceType.PrefabFile, alt, new BouncingPlagueRocketPrefab( model, radius, Flight( alternate ), blast, motor, trail,
			classes[alternate].Rebound.Value, classes[alternate].SeekGravity.Value * unit, assets.RegisterSpriteEffect( context, "FX/SparkHitProjectile" ),
			Inherited( alternate, e => e.BounceSound ) ) );
		float fire = Inherited( key, e => e.PrimarySpeed ).Value, secondary = Inherited( key, e => e.AlternateSpeed ).Value, reload = Inherited( key, e => e.ReloadSpeed ).Value;
		float variation = (Inherited( key, e => e.SpeedVariation ) ?? 0) / fire;
		context.Add( ResourceType.AnimationGraph, graph, new ShotCycleGraph( mesh, idle, draw, fire, secondary, reload, canister: true, maxSpeedExtra: variation, reloadClip: "Shoot1Unload", skipEmptyReload: true, alternateReloadClip: "Shoot2Unload" ) );
		return new( mesh, main, ammo, Inherited( pickup, e => e.AmmoGiveCount ) ?? 0, assets.RegisterWeaponSound( context, Inherited( key, e => e.FireSound ) ),
			Inherited( key, e => e.FireOffset ).Value, draw, fire, secondary, reload, variation, alt, assets.RegisterWeaponSound( context, Inherited( key, e => e.AltFireSound ) ) );

		Rocket.FlightSettings Flight( string projectile ) => new( Inherited( projectile, e => e.ProjectileSpeed ).Value * unit, 0, Inherited( projectile, e => e.BlastOffSpeed ).Value * unit,
			Inherited( projectile, e => e.Thrust ).Value * unit, Inherited( projectile, e => e.ProjectileMaxSpeed ).Value * unit,
			Vector3.Up * (Inherited( projectile, e => e.SeekGravity ) ?? 0) * unit, Inherited( projectile, e => e.DefaultFuel ).Value, Inherited( projectile, e => e.FallTime ).Value );
	}

	void RegisterPlagueExplosion( MountContext context, WeaponAssets assets )
	{
		const string effect = "FX/PlagueExplosion";
		var settings = classes[effect];
		var layers = new[] { assets.RegisterSpriteEffect( context, "FX/ChemBase" ), assets.RegisterChemicalPillar( context, settings.FireballEffect ) };
		context.Add( ResourceType.PrefabFile, $"effects/{effect}.prefab", new PlagueExplosionPrefab( Inherited( effect, e => e.BlastDelay ).Value,
			settings.BlastDamage.Value, settings.BlastRadius.Value * Units.InchesPerUnit, settings.BlastForce.Value * Units.InchesPerUnit,
			settings.GasDamage.Value, settings.GasRadius.Value * Units.InchesPerUnit, layers, settings.BlastAirSound ) { ExplosiveDamage = IsExplosiveDamage( effect ), HearingRange = ExplosionHearingRange( effect ) } );
	}
}

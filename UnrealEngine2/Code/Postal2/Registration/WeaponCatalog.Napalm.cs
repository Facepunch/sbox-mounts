using System.Linq;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	CanisterLauncherSetup RegisterNapalmLauncher( MountContext context, WeaponAssets assets, Sandbox.BaseFileSystem files, string mesh, string graph, string ammo,
		string pickup, float idle, float draw )
	{
		const string key = "Inventory/NapalmWeapon";
		const string feeder = "FX/NapalmPourFeeder";
		const string projectile = "Inventory/NapalmProjectile";
		const string path = "entities/projectiles/" + projectile + ".prefab";
		var round = classes[projectile];
		var trailPath = RegisterFuelTrail( context, assets, files, feeder );
		context.Add( ResourceType.PrefabFile, path, new NapalmCanisterPrefab( round.Model, round.ProjectileSpeed.Value,
			Inherited( projectile, e => e.TossZ ) ?? 0, round.Acceleration.Value, round.LifeSpan.Value, round.ProjectileRadius.Value,
			round.MinimumBounceSpeed.Value, round.Rebound.Value, round.Spin.Value, round.BounceSpin.Value, round.SpinDamping.Value,
			round.ProjectileHealth.Value, Inherited( projectile, e => e.Mass ).Value,
			round.ProjectileDamage.Value, round.MomentumTransfer.Value, round.BounceSound,
			assets.RegisterLineEffect( context, feeder, "StripEmitter", true ),
			classes[feeder].PourSpeed.Value, classes[feeder].PourLift.Value,
			Inherited( feeder, e => e.PourVariance ).Value, Inherited( feeder, e => e.ArcSamples ).Value, Inherited( feeder, e => e.DripInterval ).Value, trailPath ) );
		float fire = Inherited( key, e => e.PrimarySpeed ).Value;
		float alt = Inherited( key, e => e.AlternateSpeed ).Value;
		float reload = Inherited( key, e => e.ReloadSpeed ).Value;
		float variation = (Inherited( key, e => e.SpeedVariation ) ?? 0) / fire;
		context.Add( ResourceType.AnimationGraph, graph, new ShotCycleGraph( mesh, idle, draw, fire, alt, reload,
			canister: true, maxSpeedExtra: variation, reloadClip: "Shoot1Unload", skipEmptyReload: true ) );
		return new( mesh, path, ammo, Inherited( pickup, e => e.AmmoGiveCount ) ?? 0,
			assets.RegisterWeaponSound( context, Inherited( key, e => e.FireSound ) ), Inherited( key, e => e.FireOffset ).Value,
			draw, fire, alt, reload, variation );
	}

	string RegisterFuelTrail( MountContext context, WeaponAssets assets, Sandbox.BaseFileSystem files, string feeder )
	{
		var trail = Inherited( feeder, e => e.FluidTrail );
		var layer = ReadEmitters( trail, files ).Single();
		var starter = Inherited( trail, e => e.TrailStarter );
		var streak = Inherited( trail, e => e.TrailFire );
		var burn = new FuelTrailPrefab.Burn( assets.RegisterSpriteEffect( context, streak, true ), assets.RegisterSpriteEffect( context, "FX/SmokeStreak", true ),
			Inherited( streak, e => e.ParticleSpacing ).Value, Inherited( streak, e => e.FadeTime ).Value, Inherited( streak, e => e.WaitAfterFadeTime ).Value,
			Inherited( streak, e => e.ProjectileDamage ).Value, Inherited( streak, e => e.FireRadius ).Value,
			Inherited( streak, e => e.FireHeight ).Value, Inherited( streak, e => e.LifeSpan ).Value, Inherited( streak, e => e.FireHealth ).Value );
		var marks = assets.RegisterLayer( context, trail, layer, true );
		var trailPath = $"entities/fluids/{trail}.prefab";
		context.Add( ResourceType.PrefabFile, trailPath, new FuelTrailPrefab( marks, assets.RegisterSpriteEffect( context, starter, true ),
			Inherited( starter, e => e.VelocityMagnitude ).Value, layer.Size.x, Inherited( trail, e => e.FluidRadius ).Value,
			classes[trail].ProjectileRadius.Value - Inherited( trail, e => e.FluidRadius ).Value, classes[trail].LifeSpan.Value, burn ) );
		return trailPath;
	}
}

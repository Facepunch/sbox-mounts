using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	GrenadeLauncherSetup RegisterGrenadeLauncher( MountContext context, WeaponAssets assets, string mesh, string graph, string ammo,
		string pickup, float idle, float draw )
	{
		const string key = "EDStuff/GrenadeLauncherWeapon";
		const string round = "EDStuff/GrenadeLauncherProjectile";
		var defaults = classes[round];
		RegisterGrenade( context, round, "FX/GrenadeExplosion", assets.RegisterSpriteEffect( context, "FX/SmokeHitPuffMelee" ), null,
			flightEffect: assets.RegisterSpriteEffect( context, "FX/GrenadeTrail", true ) );
		float fire = Inherited( key, e => e.PrimarySpeed ).Value;
		float dualFire = Inherited( key, e => e.AlternateSpeed ).Value;
		context.Add( ResourceType.AnimationGraph, graph, new GrenadeLauncherGraph( mesh, idle, draw, fire, dualFire ) );
		return new( mesh, $"entities/projectiles/{round}.prefab", Inherited( key, e => e.CatGrenadeClass ), Inherited( key, e => e.CatRocketClass ), ammo, Inherited( pickup, e => e.AmmoGiveCount ).Value,
			assets.RegisterWeaponSound( context, Inherited( key, e => e.FireSound ) ), draw, fire, dualFire, Inherited( key, e => e.FireOffset ).Value,
			defaults.ProjectileSpeed.Value, defaults.TossZ.Value, defaults.ThrowMod.Value );
	}
}

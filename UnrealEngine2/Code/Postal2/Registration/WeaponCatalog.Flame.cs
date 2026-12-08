using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	FlameSetup RegisterFlamethrower( MountContext context, WeaponAssets assets, string key, string visuals, string ammo, string mesh, string graph, float idleSpeed, float drawSpeed )
	{
		float prep = Inherited( key, e => e.StreamPrep ).Value, end = Inherited( key, e => e.StreamEnd ).Value;
		float fire = Inherited( key, e => e.PrimarySpeed ).Value, variation = Inherited( key, e => e.SpeedVariation ).GetValueOrDefault() / fire;
		context.Add( ResourceType.AnimationGraph, graph, new FlamethrowerGraph( mesh, idleSpeed, drawSpeed, prep, fire, end, variation ) );
		var projectile = Inherited( key, e => e.Projectile );
		var round = classes[projectile];
		var effect = assets.RegisterSpriteEffect( context, round.WakeClass );
		var ground = RegisterGroundFire( context, assets, "effects/flame_ground_fire.prefab", round.ExplosionClass, Inherited( round.ExplosionClass, e => e.PuddleEffect ) );
		var path = $"entities/projectiles/{projectile}.prefab";
		context.Add( ResourceType.PrefabFile, path, new FlameProjectilePrefab( effect, ground, round.FlameGrowth.Value, round.ProjectileSpeed.Value, round.ProjectileRadius.Value,
			round.ProjectileDamage.Value, round.MultiplayerDamage.Value, Inherited( projectile, e => e.MomentumTransfer ) ?? 0 ) );
		return new FlameSetup( mesh, path, Inherited( key, e => e.FireOffset ).Value, ammo, Inherited( visuals, e => e.AmmoGiveCount ).Value,
			drawSpeed, prep, fire, end, variation, Inherited( key, e => e.FuelRate ).Value,
			Cue( context, Inherited( key, e => e.StartSound ) ), assets.RegisterWeaponSound( context, Inherited( key, e => e.LoopSound ), true ),
			Cue( context, Inherited( key, e => e.EndSound ) ) );

		string Cue( MountContext context, string sample )
		{
			string path = $"sounds/weapons/{key}/{sample}.sound";
			context.Add( ResourceType.GameResource, path, new WeaponSound( $"sounds/{sample}.vsnd", pitch: 1 ) { Distance = 1000 * Units.InchesPerUnit } );
			return path;
		}
	}
}

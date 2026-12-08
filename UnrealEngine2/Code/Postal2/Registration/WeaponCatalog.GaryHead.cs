using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	GaryHeadSetup RegisterGaryHead( MountContext context, WeaponAssets assets, string key, string mesh, string graph, string idle, string draw, float idleSpeed, float drawSpeed )
	{
		var entry = classes[key];
		float primary = Inherited( key, e => e.PrimarySpeed ).Value, alternate = Inherited( key, e => e.AlternateSpeed ).Value;
		var attacks = new AttackAnimations( primary, Inherited( key, e => e.SpeedVariation ) ?? 0, alternate ) { Swings = [new( "Point" ), new( "Point", true )] };
		context.Add( ResourceType.AnimationGraph, graph, new WeaponViewGraph( mesh, idleSpeed, drawSpeed, attacks, idle, draw ) );
		return new( RegisterHead( context, entry.Projectile, false ), RegisterHead( context, entry.AlternateProjectile, true ), mesh, draw, drawSpeed, attacks, Inherited( key, e => e.FireOffset ).Value );

		string RegisterHead( MountContext context, string projectile, bool homing )
		{
			const float u = Units.InchesPerUnit;
			var head = classes[projectile];
			var guidance = homing ? new GaryHead.Guidance( head.SeekStart.Value, head.SeekInterval.Value, head.SeekAdjust.Value,
				head.VelocityMagnitude.Value * u, head.SeekThrust.Value * u, head.SeekRandomChance.Value, head.SeekRandomMagnitude.Value * u,
				Inherited( projectile, e => e.Rebound ).Value, Inherited( projectile, e => e.SpinDamping ).Value ) : default;
			string path = $"entities/projectiles/{projectile}.prefab";
			context.Add( ResourceType.PrefabFile, path, new GaryHeadPrefab( Inherited( projectile, e => e.Mesh ),
				Inherited( projectile, e => e.ProjectileRadius ).Value * u, Inherited( projectile, e => e.ProjectileSpeed ).Value * u,
				Inherited( projectile, e => e.ProjectileMaxSpeed ).Value * u, Inherited( projectile, e => e.Spin ).Value * (360f / 65536),
				guidance, assets.RegisterSpriteEffect( context, Inherited( projectile, e => e.FluidTrail ), true ), Inherited( projectile, e => e.ExplosionClass ),
				assets.RegisterWeaponSound( context, Inherited( projectile, e => e.StartSound ) ), assets.RegisterWeaponSound( context, Inherited( projectile, e => e.LoopSound ), true ) ) );
			return path;
		}
	}
}

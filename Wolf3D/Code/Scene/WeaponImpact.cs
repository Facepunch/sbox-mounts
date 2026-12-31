using Sandbox;
using Sandbox.Npcs;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	[ConVar( "wolf3d_prop_force" )] public static float PropForce { get; set; } = 300;

	// weapon_wolf3d_base.lua FinishBulletShot. Independent of actor selection, even for the knife.
	bool FinishBulletShot( GameObject owner, GameObject gun, int tier, Vector3 direction, SceneTraceResult impact )
	{
		var water = Scene.Trace.Ray( impact.StartPosition, impact.EndPosition ).WithAnyTags( "water", "slime" )
			.HitTriggersOnly().IgnoreGameObjectHierarchy( owner ).Run();
		if ( water.Hit ) WaterSplash( water.EndPosition );

		var obj = impact.GameObject;
		if ( !impact.Hit || !obj.IsValid() || obj.Tags.Has( "wolf3dsolid" ) || obj.Tags.Has( "wolfgrip" ) ||
			obj.GetComponentInParent<PlayerController>().IsValid() || obj.GetComponentInParent<WolfEnemy>().IsValid() || obj.GetComponentInParent<WolfGun>().IsValid() ||
			obj.GetComponentInParent<WolfBonus>().IsValid() || obj.GetComponentInParent<MapUse>().IsValid() ||
			obj.GetComponentInParent<WolfMissile>().IsValid() ) return false;

		var vehicle = tier > 0 ? VehicleRoot( obj ) : null;
		if ( !vehicle.IsValid() && obj.GetComponentInParent<BaseNpc>().IsValid() ) return false;

		var point = impact.EndPosition + direction * .15f;
		var body = impact.Body;
		if ( body.IsValid() && body.BodyType == PhysicsBodyType.Dynamic )
			body.ApplyImpulseAt( point, direction * (body.Mass * PropForce) );

		if ( vehicle.IsValid() )
		{
			int roll = Equipment.Damage( Simulation, tier, WeaponDistance( owner.WorldPosition, vehicle.WorldPosition ), false );
			VehicleHit( vehicle, obj, owner, gun, point, roll, tier is 1 or 2, false );
			return true;
		}

		// Brush breakables may have no movable body. The fixed damage still applies.
		if ( obj.GetComponentInParent<IDamageable>() is not { } prop ) return false;
		int amount = tier switch { 0 => 15, 1 => 5, 2 => 8, _ => 12 };
		var hit = new DamageInfo( amount, owner, gun ) { Position = point };
		hit.Tags.Add( tier == 0 ? "slash" : "bullet" );
		SubmitWorldHit( prop, hit );
		return false;
	}

	// Sandbox Explosion.Spawn sets RadiusDamage.Ignore to the exact source, but
	// dynamite does not pass its shooter's identity through to the explosion.
	(GameObject Receiver, GameObject Shooter) activeHit;

	void SubmitWorldHit( IDamageable target, in DamageInfo hit )
	{
		var previous = activeHit;
		activeHit = ((target as Component)?.GameObject, hit.Attacker);
		try { target.OnDamage( hit ); }
		finally { activeHit = previous; }
	}

	internal GameObject KillSource( in DamageInfo hit, GameObject victim )
	{
		var source = hit.Attacker;
		if ( source.IsValid() && source.GetComponentInParent<PlayerController>( true ).IsValid() ) return source;

		// The game (rather than the mount assembly) owns drivers, thrown-prop
		// history and impact ownership. Resolve only on the lethal transition.
		var find = Game.TypeLibrary.GetType( "DamageBlame" )?.GetStaticMethod( "Find" );
		if ( find?.Invoke( null, new object[] { hit, victim } ) is Component player && player.IsValid() )
			return player.GameObject;

		if ( source.IsValid() && source.GetComponentInChildren<RadiusDamage>() is { } blast &&
			blast.Attacker == source && blast.Ignore.IsValid() )
		{
			if ( activeHit.Shooter.IsValid() && blast.Ignore == activeHit.Receiver ) return activeHit.Shooter;
			// A thrown explosive may have a handler even though the blast does not.
			var explosive = new DamageInfo( hit.Damage, blast.Ignore, blast.Ignore );
			if ( find?.Invoke( null, new object[] { explosive, victim } ) is Component handler && handler.IsValid() )
				return handler.GameObject;
		}
		return source;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void WaterSplash( Vector3 point )
	{
		if ( Application.IsHeadless ) return;
		var surface = WaterBody.FindSurface( Scene, point );
		if ( surface.IsValid() ) surface.CreateBulletSplash( point );
		else
		{
			// Mounted BSP water/slime triggers have no WaterBody. The core prefab self-destructs.
			var effect = GameObject.Clone( "prefabs/effects/water/splash_small.prefab", new Transform( point ) );
			effect.NetworkMode = NetworkMode.Never;
		}
	}
}

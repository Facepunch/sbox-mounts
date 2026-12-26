using Sandbox;
using Sandbox.Npcs;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	[ConVar( "bstone_prop_force" )] public static float PropForce { get; set; } = 300;

	// INpcDrivable lives in the current game's assembly. Resolve it at hit time so
	// reloads and mounting into games without Sandbox do not leave stale types.
	static GameObject VehicleRoot( GameObject hit )
	{
		if ( !hit.IsValid() || hit.GetComponentInParent<PlayerController>().IsValid() ) return null;
		var type = Game.TypeLibrary.GetType( "INpcDrivable" )?.TargetType;
		for ( var obj = hit; obj.IsValid(); obj = obj.Parent )
		{
			if ( obj.Tags.Has( "vehicle", includeAncestors: false ) || type != null && obj.Components.Get( type, FindMode.Enabled | FindMode.InSelf ).IsValid() )
				return obj;
			// A passenger parented to a seat is still an NPC, not the chassis.
			if ( obj.GetComponent<BaseNpc>().IsValid() ) return null;
		}
		return null;
	}

	static IDamageable VehicleReceiver( GameObject root, GameObject part )
	{
		for ( var obj = part; obj.IsValid(); obj = obj.Parent )
		{
			if ( obj.GetComponent<IDamageable>() is { } target ) return target;
			if ( obj == root ) break;
		}
		return null;
	}

	static void VehicleHit( GameObject root, GameObject part, GameObject source, GameObject gun, Vector3 point, int amount )
	{
		if ( amount <= 0 ) return;
		var hit = new DamageInfo( amount, source, gun ) { Position = point };
		hit.Tags.Add( "bullet" );
		VehicleReceiver( root, part )?.OnDamage( hit );
	}

	internal bool VehicleBullet( BlakeActor actor, Component p, int amount )
	{
		var ray = Scene.Trace.Ray( actor.Center, AimCenter( p ) )
			.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		var vehicle = VehicleRoot( ray.GameObject );
		if ( !vehicle.IsValid() ) return false;
		VehicleHit( vehicle, ray.GameObject, actor.GameObject, actor.GameObject, ray.EndPosition, amount );
		return true;
	}

	// FinishBulletShot is separate from the cone search.
	bool FinishBulletShot( GameObject owner, GameObject gun, Vector3 direction, SceneTraceResult impact )
	{
		var water = Scene.Trace.Ray( impact.StartPosition, impact.EndPosition ).WithAnyTags( "water", "slime" )
			.HitTriggersOnly().IgnoreGameObjectHierarchy( owner ).Run();
		if ( water.Hit ) WaterSplash( water.EndPosition );

		var obj = impact.GameObject;
		if ( !impact.Hit || !obj.IsValid() || obj.GetComponentInParent<PlayerController>().IsValid() ||
			obj.GetComponentInParent<BlakeActor>().IsValid() || obj.GetComponentInParent<BlakeGun>().IsValid() ||
			obj.GetComponentInParent<BlakeObject>().IsValid() || obj.GetComponentInParent<BlakeUse>().IsValid() ) return false;

		var vehicle = VehicleRoot( obj );
		if ( !vehicle.IsValid() && obj.GetComponentInParent<BaseNpc>().IsValid() ) return false;

		var point = impact.EndPosition + direction * .15f;
		var body = impact.Body;
		if ( body.IsValid() && body.BodyType == PhysicsBodyType.Dynamic )
			body.ApplyImpulseAt( point, direction * (body.Mass * PropForce) );

		if ( vehicle.IsValid() )
		{
			int tiles = Distance( owner.WorldPosition - WorldPosition, vehicle.WorldPosition - WorldPosition );
			if ( Attack.Damage( tiles, ByteRoll(), ByteRoll ) is int amount )
				VehicleHit( vehicle, obj, owner, gun, point, amount );
			return true;
		}
		if ( obj.GetComponentInParent<IDamageable>() is not { } prop ) return false;
		var hit = new DamageInfo( 5, owner, gun ) { Position = point };
		hit.Tags.Add( "bullet" );
		prop.OnDamage( hit );
		return false;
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

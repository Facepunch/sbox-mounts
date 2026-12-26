using System;
using Sandbox;
using Sandbox.Npcs;

namespace BlakeStone;

// Sandbox keeps both modes on its Physgun. Its public synced GrabState is
// game-defined, so the mount reads it via TypeLibrary without a package link.
public sealed partial class BlakeWorld
{
	const int GrabLimit = 128;
	int grabCount;
	internal void LostProxy() => grabCount--;

	internal static bool Pull( Component tool, out Rigidbody body, out bool held )
	{
		body = null;
		held = false;
		if ( !tool.IsValid() ) return false;
		var type = Game.TypeLibrary.GetType( tool.GetType() );
		if ( type?.Name != "Physgun" ) return false;
		if ( type.GetProperty( "PullActive" )?.GetValue( tool ) is not true ) return false;
		var state = type.GetProperty( "_state" )?.GetValue( tool );
		if ( state == null ) return false;
		var grip = Game.TypeLibrary.GetType( state.GetType() );
		if ( grip == null ) return false;
		held = grip.GetProperty( "Active" ).GetValue( state ) is true;
		if ( !held ) state = type.GetProperty( "_stateHovered" )?.GetValue( tool );
		if ( state == null || grip.GetProperty( "Pulling" ).GetValue( state ) is not true ) return false;
		body = grip.GetProperty( "Body" ).GetValue( state ) as Rigidbody;
		return true;
	}

	void UpdatePulls()
	{
		foreach ( var shot in projectiles )
		{
			shot.Wanted = false;
			shot.User = null;
			if ( !shot.Target.IsValid() ) shot.Target = null;
			if ( !shot.Grace.IsValid() ) shot.Grace = null;
			if ( !shot.Reflector.IsValid() ) shot.Reflector = null;
		}
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( p.GetComponentInParent<IDamageable>() is not { Health: > 0 } ||
				!Pull( p.GetComponent<BaseInventoryComponent>()?.ActiveItem, out var body, out var held ) ) continue;
			foreach ( var shot in projectiles )
			{
				if ( shot.Alien.Page == 0 ) continue;
				if ( body.IsValid() && shot.Handle.IsValid() && shot.Handle.Body == body &&
					(!shot.Holder.IsValid() || shot.Holder == p) )
				{
					shot.User = p;
					shot.Held = held;
				}
				if ( (p.EyePosition - shot.Position).LengthSquared <= 1100 * 1100 ) shot.Wanted = true;
			}
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void AdjustFlight( int id, BlakeGrip grip, Vector3 pos, Vector3 dir, float age )
	{
		if ( flight.TryGetValue( id, out var image ) && image.IsValid() )
			image.GetComponent<ProjectileEffect>()?.Adjust( grip, pos, dir, age );
	}

	bool ServiceGrab( Projectile shot, out bool ended )
	{
		ended = false;
		if ( shot.Handle != null && !shot.Handle.IsValid() ) { ended = true; return true; }
		if ( shot.User.IsValid() )
		{
			var pos = shot.Handle.WorldPosition;
			var wall = Scene.Trace.Ray( shot.Position, pos ).WithTag( "world" ).Run();
			if ( wall.Hit ) { shot.Position = wall.EndPosition; ended = true; return true; }
			if ( !shot.Paused )
			{
				shot.PauseAt = Time.Now;
				AdjustFlight( shot.Id, shot.Handle, pos, default, shot.PauseAt - shot.Born );
			}
			shot.Paused = true;
			shot.Holder = shot.User;
			shot.Position = pos;
			shot.Handle.Body.MassOverride = shot.Held ? 1 : .25f;
			return true;
		}
		if ( shot.Paused )
		{
			shot.Born += Time.Now - shot.PauseAt;
			shot.Updated = Time.Now;
			shot.Paused = false;
			shot.Position = shot.Handle.WorldPosition;
			shot.Handle.Body.MassOverride = 1;
			if ( shot.Launching && shot.Holder.IsValid() )
			{
				shot.Reflector = shot.Holder.GameObject;
				shot.Reflected = true;
				shot.Direction = shot.Aim * shot.Direction.Length;
			}
			shot.Grace = shot.Holder.IsValid() ? shot.Holder.GameObject : null;
			shot.Holder = null;
			shot.Held = shot.Launching = false;
			AdjustFlight( shot.Id, null, shot.Position, shot.Direction, Time.Now - shot.Born );
		}
		if ( !shot.Wanted ) { shot.RemoveGrip(); return false; }
		if ( !shot.Handle.IsValid() && grabCount < GrabLimit )
		{
			var go = new GameObject( true, "Blake projectile grip" ) { WorldPosition = shot.Position };
			go.Tags.Add( "physgun_unfreezable", "blakegrip" );
			var sphere = go.AddComponent<SphereCollider>();
			sphere.Radius = 6;
			var body = go.AddComponent<Rigidbody>();
			body.Gravity = false;
			body.EnableImpactDamage = false;
			body.MassOverride = 1;
			shot.Handle = go.AddComponent<BlakeGrip>();
			shot.Handle.Body = body;
			shot.Handle.Shot = shot;
			shot.Handle.Controller = this;
			grabCount++;
			go.NetworkSpawn( true, null );
		}
		return false;
	}

	IDamageable ReflectedTarget( Projectile shot, Vector3 pos )
	{
		foreach ( var obj in Scene.FindInPhysics( new Sandbox.Sphere( pos, 144 ) ) )
		{
			if ( !obj.IsValid() || obj == shot.Reflector || obj == shot.Grace ) continue;
			var root = VehicleRoot( obj );
			if ( root.IsValid() && root != shot.Grace && root != shot.Reflector &&
				VehicleReceiver( root, obj ) is { Health: > 0 } vehicle )
			{
				var delta = pos - root.GetBounds().Center;
				if ( AlienShot.Contact( delta.x, delta.y, delta.z ) ) return vehicle;
				continue;
			}
			var actor = obj.GetComponent<BlakeActor>();
			if ( actor.IsValid() ? !actor.Shootable || actor.Friendly : obj.GetComponent<BaseNpc>() is not { Health: > 0 } ) continue;
			var d = pos - obj.GetBounds().Center;
			if ( AlienShot.Contact( d.x, d.y, d.z ) ) return obj.GetComponent<IDamageable>();
		}
		return null;
	}
}

public sealed class BlakeGrip : Component
{
	[Sync( SyncFlags.FromHost )] public Rigidbody Body { get; set; }
	internal BlakeWorld.Projectile Shot;
	internal BlakeWorld Controller;
	protected override void OnStart()
	{
		if ( Body.IsValid() && Body.PhysicsBody.IsValid() ) Body.PhysicsBody.EnableSolidCollisions = false;
	}
	protected override void OnUpdate()
	{
		// Reject an ordinary beam locally before it becomes a grip. Only a
		// matching right-click state on the host can ever move the projectile.
		if ( Application.IsHeadless || !Body.IsValid() ) return;
		bool allow = Input.Down( "attack2" );
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( p.IsProxy ) continue;
			if ( BlakeWorld.Pull( p.GetComponent<BaseInventoryComponent>()?.ActiveItem, out var body, out var held ) &&
				body == Body && held )
			{
				allow = true;
				if ( Input.Pressed( "attack1" ) ) LaunchHeld( p );
			}
		}
		// A remote pull must be able to acquire its first hover on the host.
		if ( Networking.IsHost && Shot != null && Shot.Wanted ) allow = true;
		GameObject.Tags.Set( "physgun_disabled", !allow );
	}
	[Rpc.Host]
	void LaunchHeld( PlayerController player )
	{
		if ( !player.IsValid() || player.Network.Owner != Rpc.Caller || Shot == null ||
			Shot.Holder != player || !Shot.Held || Shot.Launching ) return;
		Shot.Aim = player.EyeAngles.Forward;
		Shot.Launching = true;
	}
	protected override void OnDestroy()
	{
		if ( Controller.IsValid() ) Controller.LostProxy();
		Shot = null;
	}
}

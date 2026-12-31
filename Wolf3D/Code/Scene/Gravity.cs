using System;
using Sandbox;
using Sandbox.Npcs;

namespace Wolf3D;

// Sandbox keeps both modes on its Physgun. Its public synced GrabState is
// game-defined, so the mount reads it via TypeLibrary without a package link.
public sealed partial class WolfWorld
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
		foreach ( var shot in missiles )
		{
			if ( !shot.IsValid() ) continue;
			shot.Wanted = false;
			shot.User = null;
			// projectile_gravity.lua PlayerDisconnected, including paused flights.
			if ( !shot.Target.IsValid() ) shot.Target = null;
			if ( !shot.Grace.IsValid() ) shot.Grace = null;
			if ( !shot.Reflector.IsValid() ) shot.Reflector = null;
		}
		foreach ( var p in controllers )
		{
			if ( !p.IsValid() || !Pull( p.GetComponent<BaseInventoryComponent>()?.ActiveItem, out var body, out var held ) ) continue;
			foreach ( var shot in missiles )
			{
				if ( !shot.IsValid() ) continue;
				if ( body.IsValid() && shot.Handle.IsValid() && shot.Handle.Body == body )
				{
					if ( !shot.Holder.IsValid() || shot.Holder == p )
					{
						shot.User = p;
						shot.Held = held;
					}
				}
				if ( (p.EyePosition - shot.WorldPosition).LengthSquared <= 1100 * 1100 ) shot.Wanted = true;
			}
		}
	}

	bool ServiceGrab( WolfMissile shot, out bool ended )
	{
		ended = false;
		if ( shot.Handle != null && !shot.Handle.IsValid() ) { ended = true; return true; }
		if ( shot.User.IsValid() )
		{
			var pos = shot.Handle.WorldPosition;
			var wall = Scene.Trace.Ray( shot.WorldPosition, pos ).WithTag( "world" ).WithoutTags( "wolfdecor" ).Run();
			if ( wall.Hit )
			{
				WallImpact( shot, wall.EndPosition );
				ended = true;
				return true;
			}
			if ( !shot.Paused ) shot.PauseAt = Time.Now;
			shot.Paused = true;
			shot.Holder = shot.User;
			shot.WorldPosition = pos;
			shot.Handle.Body.MassOverride = shot.Held ? 1 : .25f;
			return true;
		}
		if ( shot.Paused )
		{
			shot.Expires += Time.Now - shot.PauseAt;
			shot.Paused = false;
			shot.Origin = shot.WorldPosition;
			ref var flight = ref shot.Flight;
			flight.X = flight.Y = flight.Z = 0;
			if ( shot.Launching && shot.Holder.IsValid() )
			{
				shot.Reflector = shot.Holder.GameObject;
				shot.Reflected = true;
				var d = shot.Aim;
				flight = new DosProjectile( flight.Kind, d.x, d.y, d.z, !Portable ) { Phase = flight.Phase, Remaining = flight.Remaining };
				shot.Yaw = flight.Yaw;
			}
			shot.Grace = shot.Holder.IsValid() ? shot.Holder.GameObject : null;
			shot.Holder = null;
			shot.Held = shot.Launching = false;
		}
		if ( !shot.Wanted ) { shot.RemoveGrip(); return false; }
		if ( !shot.Handle.IsValid() && grabCount < GrabLimit )
		{
			var go = new GameObject( true, "Wolf projectile grip" ) { WorldPosition = shot.WorldPosition };
			go.Tags.Add( "physgun_unfreezable", "wolfgrip" );
			var sphere = go.AddComponent<SphereCollider>();
			sphere.Radius = 6;
			var body = go.AddComponent<Rigidbody>();
			body.Gravity = false;
			body.EnableImpactDamage = false;
			body.MassOverride = 1;
			shot.Handle = go.AddComponent<WolfGrip>();
			shot.Handle.Body = body;
			shot.Handle.Shot = shot;
			shot.Handle.Controller = this;
			grabCount++;
			go.NetworkSpawn( true, null );
		}
		return false;
	}

	GameObject ReflectedTarget( WolfMissile shot, Vector3 pos )
	{
		foreach ( var obj in Scene.FindInPhysics( new Sphere( pos, 144 ) ) )
		{
			if ( !obj.IsValid() || obj == shot.Reflector || obj == shot.Grace ) continue;
			if ( obj.GetComponent<WolfEnemy>() is { Health: > 0 } || Eligible( obj.GetComponent<BaseNpc>() ) ||
				obj.GetComponent<PlayerController>().IsValid() && obj.GetComponentInParent<IDamageable>() is { Health: > 0 } )
			{
				var d = pos - obj.GetBounds().Center;
				if ( MathF.Abs( d.x ) < 72 && MathF.Abs( d.y ) < 72 && MathF.Abs( d.z ) < 64 ) return obj;
			}
		}
		return null;
	}
}

public sealed class WolfGrip : Component
{
	[Sync( SyncFlags.FromHost )] public Rigidbody Body { get; set; }
	internal WolfMissile Shot;
	internal WolfWorld Controller;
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
			if ( WolfWorld.Pull( p.GetComponent<BaseInventoryComponent>()?.ActiveItem, out var body, out var held ) &&
				body == Body && held )
			{
				allow = true;
				if ( Input.Pressed( "attack1" ) ) LaunchHeld( p );
			}
		}
		// A remote pull must be able to acquire its first hover on the host.
		if ( Networking.IsHost && Shot.IsValid() && Shot.Wanted ) allow = true;
		GameObject.Tags.Set( "physgun_disabled", !allow );
	}
	[Rpc.Host]
	void LaunchHeld( PlayerController player )
	{
		if ( !player.IsValid() || player.Network.Owner != Rpc.Caller || !Shot.IsValid() ||
			Shot.Holder != player || !Shot.Held || Shot.Launching ) return;
		Shot.Aim = player.EyeAngles.Forward;
		Shot.Launching = true;
	}
	protected override void OnDestroy()
	{
		if ( Controller.IsValid() ) Controller.LostProxy();
	}
}

public sealed partial class WolfMissile
{
	internal WolfGrip Handle;
	internal PlayerController Holder, User;
	internal GameObject Reflector, Grace;
	// G.Attacker falls back to the world after the reflector leaves.
	// Source remains the original shooter for Schabbs' mutant ownership.
	internal GameObject Attacker => !Reflected ? Source : Reflector.IsValid() ? Reflector : World.GameObject;
	internal Vector3 Aim;
	internal bool Paused, Held, Wanted, Launching, Reflected;
	internal float PauseAt;
	internal void RemoveGrip()
	{
		if ( Handle.IsValid() ) Handle.GameObject.Destroy();
		Handle = null;
	}
	protected override void OnDestroy() => RemoveGrip();
}

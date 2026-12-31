using Sandbox;
using System;
using System.Collections.Generic;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	// Active shots live with this map, independently of the shooter's corpse.
	readonly List<WolfMissile> missiles = [];

	void LaunchAtPlayer( DosWorld.Actor actor, DosWorld.Player target, Missile kind )
	{
		int i = Simulation.Players.IndexOf( target );
		if ( i >= 0 && controllers[i].IsValid() ) Launch( actors[actor], controllers[i].GameObject, kind );
	}

	void Launch( WolfEnemy shooter, GameObject target, Missile kind )
	{
		const float ratio = Height / 72 / 1.388625f;
		var origin = shooter.WorldPosition + Vector3.Up * (Height / 2);
		var center = target.GetBounds().Center;
		var delta = center - origin;
		if ( kind == Missile.Rocket )
			origin += (Vector3.Cross( delta.WithZ( 0 ).Normal, Vector3.Up ) * 27 - Vector3.Up * 11) * ratio;
		else if ( kind == Missile.SpearRocket )
			origin += (Vector3.Cross( delta.WithZ( 0 ).Normal, Vector3.Up ) * 21 - Vector3.Up * 16) * ratio;
		else if ( kind == Missile.HeavyRocket )
			origin += (Vector3.Cross( delta.WithZ( 0 ).Normal, Vector3.Up ) * (shooter.Actor.FiringPhase == 1 ? 21 : -21) + Vector3.Up * 10) * ratio;
		else if ( kind == Missile.Fire ) origin -= Vector3.Up * (17 * ratio);
		// Retain actor-center yaw and correct pitch only, as in PrepareProjectileLaunch.
		var aim = delta.WithZ( center.z - origin.z );
		if ( Portable ) aim = shooter.AimPoint( target, origin ) - origin;
		var dir = aim.LengthSquared > 0 ? aim.Normal : shooter.WorldRotation.Forward;
		if ( kind == Missile.HeavyRocket ) dir = Rotation.FromYaw( (shooter.Actor.FiringPhase == 1 ? -4 : 4) * (Portable ? -1 : 1) ) * dir;
		var go = new GameObject( GameObject, true, "Wolf projectile" ) { WorldPosition = origin };
		var shot = go.AddComponent<WolfMissile>();
		shot.World = this;
		shot.Guest = shooter.FromSpear != Spear;
		shot.Source = shooter.GameObject;
		shot.Target = target;
		shot.Origin = origin;
		shot.Flight = new DosProjectile( kind, dir.x, dir.y, dir.z, !Portable );
		shot.Page = shot.Flight.Page;
		shot.Yaw = shot.Flight.Yaw;
		shot.Expires = Time.Now + 6;
		go.NetworkSpawn( true, null );
		missiles.Add( shot );
		PlayCue( kind switch
		{
			Missile.SpearRocket => 72,
			Missile.HeavyRocket => 142,
			Missile.Spark => 133,
			_ => shooter.Actor.AttackCue
		}, shooter.WorldPosition, shot.Guest );
	}

	void StepMissiles( int tics )
	{
		if ( missiles.Count == 0 ) return;
		UpdatePulls();
		// Oldest first, preserving the scene random stream order.
		for ( int i = 0; i < missiles.Count; )
		{
			var shot = missiles[i];
			if ( shot.IsValid() )
			{
				if ( Advance( shot, tics ) )
				{
					if ( shot.Handle.IsValid() && !shot.Paused )
					{
						shot.Handle.WorldPosition = shot.WorldPosition;
						shot.Handle.Body.Velocity = Vector3.Zero;
					}
					i++;
					continue;
				}
				shot.RemoveGrip();
				shot.GameObject.Destroy();
			}
			missiles.RemoveAt( i );
		}
	}

	void WallImpact( WolfMissile shot, Vector3 pos )
	{
		if ( !shot.Flight.Rocket ) return;
		Puff( pos, 1, true, shot.Flight.Page, shot.Guest );
		PlayCue( shot.Flight.Kind == Missile.Rocket ? 150 : 65, pos, shot.Guest );
	}

	bool VehicleCollision( WolfMissile shot, Vector3 start, Vector3 end )
	{
		var ray = Scene.Trace.Ray( start, end ).WithoutTags( "trigger", "wolfdecor", "wolfgrip" );
		var attacker = shot.Attacker;
		if ( attacker.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( attacker );
		var hit = ray.Run();
		if ( !hit.Hit ) return false;
		var root = VehicleRoot( hit.GameObject );
		if ( !root.IsValid() ) return false;
		VehicleHit( root, hit.GameObject, attacker, shot.Source, hit.EndPosition, Simulation.Impact( shot.Flight ), false, true );
		return true;
	}

	bool Advance( WolfMissile shot, int tics )
	{
		if ( ServiceGrab( shot, out bool ended ) ) return !ended;
		if ( shot.Grace.IsValid() && !shot.Grace.GetBounds().Contains( shot.WorldPosition ) ) shot.Grace = null;
		if ( Time.Now > shot.Expires ) return false;
		ref var flight = ref shot.Flight;
		int moves = flight.BeginFrame( tics, out int smoke );
		if ( smoke > 0 ) Puff( shot.WorldPosition, smoke, false, flight.Page, shot.Guest );
		shot.Page = flight.Page;
		for ( int step = 0; step < moves; step++ )
		{
			flight.Move( tics );
			var next = shot.Origin + new Vector3( flight.X, flight.Y, flight.Z ) * (Tile / 65536f);
			var trace = Scene.Trace.Ray( shot.WorldPosition, next ).WithTag( "world" ).WithoutTags( "wolfdecor" ).Run();
			if ( trace.Hit || !Portable && Simulation.ProjectileWall( Index( next ) ) )
			{
				WallImpact( shot, trace.Hit ? trace.EndPosition : next );
				return false;
			}
			if ( VehicleCollision( shot, shot.WorldPosition, next ) ) return false;
			shot.WorldPosition = next;
			if ( shot.Reflected ) shot.Target = ReflectedTarget( shot, next );
			if ( !shot.Target.IsValid() || shot.Target == shot.Grace ) continue;
			var d = next - shot.Target.GetBounds().Center;
			if ( MathF.Abs( d.x ) >= 72 || MathF.Abs( d.y ) >= 72 || MathF.Abs( d.z ) >= 64 ) continue;
			// The DOS contact box can reach a seated target before the flight reaches the hull.
			if ( VehicleCollision( shot, next, next - d ) ) return false;
			int damage = Simulation.Impact( flight );
			var attacker = shot.Attacker;
			if ( damage > 0 && attacker.IsValid() )
			{
				var info = new DamageInfo( damage, attacker, shot.Source ) { Position = next };
				if ( flight.Rocket || flight.Kind == Missile.Spark ) BlastTags( ref info );
				if ( flight.Kind == Missile.Needle ) NeedleHit( shot, info );
				else shot.Target.GetComponentInParent<IDamageable>()?.OnDamage( info );
			}
			return false;
		}
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Puff( Vector3 pos, int count, bool boom, int rocket, bool guest )
	{
		if ( Application.IsHeadless ) return;
		for ( int i = 0; i < count; i++ )
		{
			var go = new GameObject( GameObject, true, boom ? "Rocket impact" : "Rocket smoke" )
			{ NetworkMode = NetworkMode.Never, WorldPosition = pos };
			var puff = go.AddComponent<WolfMissile>();
			puff.World = this;
			puff.Guest = guest;
			puff.Page = rocket + (boom ? 12 : 8);
			puff.Born = Time.Now;
			puff.Explosion = boom;
		}
	}
}

public sealed partial class WolfMissile : Component
{
	[Sync( SyncFlags.FromHost )] public WolfWorld World { get; set; }
	[Sync( SyncFlags.FromHost )] public int Page { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Guest { get; set; }
	[Sync( SyncFlags.FromHost )] public float Yaw { get; set; }
	internal DosProjectile Flight;
	internal GameObject Source, Target;
	internal Vector3 Origin;
	internal float Expires;
	// Only local effects have a start time. SOD blast 319 aliases a live WL6 needle frame.
	internal float? Born;
	internal bool Explosion;
	SpriteRenderer visual;
	int shown;

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !World.IsValid() || Page == 0 ) return;
		int page = Page;
		if ( Born is float born )
		{
			int elapsed = (int)((Time.Now - born) * 70);
			if ( elapsed >= (Explosion ? 18 : 15) ) { GameObject.Destroy(); return; }
			page += Explosion ? elapsed / 6 : Math.Max( 0, elapsed / 3 - 1 );
		}
		else if ( Page is 292 or 307 or 370 && Scene.Camera.IsValid() )
		{
			var toEye = (Scene.Camera.WorldPosition - WorldPosition).WithZ( 0 );
			if ( toEye.LengthSquared >= 1 ) page += (int)MathF.Floor( (toEye.EulerAngles.yaw - Yaw + 22.5f) / 45 ) & 7;
		}
		if ( shown == page && visual.IsValid() ) return;
		if ( !visual.IsValid() )
		{
			float size = Explosion ? 40 : 37.5f;
			var child = new GameObject( GameObject, true, "Projectile sprite" )
			{ NetworkMode = NetworkMode.Never, LocalPosition = Vector3.Down * (size / 2) };
			visual = World.Billboard( child, page, new Vector2( size ), Guest );
		}
		else visual.Sprite = World.Image( page, Guest );
		visual.PlayAnimation( 0 );
		shown = page;
	}
}

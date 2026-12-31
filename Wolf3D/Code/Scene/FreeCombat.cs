using System;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Navigation;
using System.Collections.Generic;
using static Wolf3D.DosWorld;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	GameObject noiseSource;
	Vector3 noisePosition;
	float noiseUntil;
	internal void ReportShot( GameObject source )
	{
		Simulation.Noise = true;
		noiseSource = source;
		noisePosition = source.WorldPosition;
		noiseUntil = Time.Now + .15f;
	}

	internal void BindFree( WolfEnemy npc, int facing, bool transformed = false )
	{
		var a = new Actor( Simulation, -1, (DosWorld.Kind)npc.Archetype, (4 - facing) & 7 )
		{
			Facing = facing,
			Transformed = transformed,
			Probe = npc.ProbeDirection,
			FromSpear = npc.FromSpear
		};
		if ( a.Spectre ) a.FreeRevival = npc.RevivalClear;
		npc.Actor = a;
		npc.World = this;
		actors.Add( a, npc );
		Enemies.Add( npc );
		Simulation.Actors.Add( a );
		npc.Publish();
	}

	bool TargetAlive( GameObject obj )
	{
		if ( !obj.IsValid() ) return false;
		if ( obj.GetComponent<BaseNpc>() is { } npc ) return Eligible( npc );
		return !Simulation.IgnorePlayers && obj.GetComponent<PlayerController>().IsValid() && obj.GetComponentInParent<IDamageable>() is { Health: > 0 };
	}

	GameObject FindFreeTarget( WolfEnemy npc )
	{
		if ( TargetAlive( npc.Retaliation ) && npc.Sees( npc.Retaliation ) ) return npc.Retaliation;
		npc.Retaliation = null;
		var a = npc.Actor;
		bool acquiring = !a.Engaged;
		if ( acquiring && !a.Boss && Time.Now < noiseUntil && TargetAlive( noiseSource ) &&
			(npc.WorldPosition - noisePosition).LengthSquared < 2000 * 2000 ) return noiseSource;
		float best = acquiring ? float.PositiveInfinity : a.SearchRange * a.SearchRange;
		GameObject chosen = null;
		void Check( GameObject obj )
		{
			var d = obj.WorldPosition - npc.WorldPosition;
			if ( d.LengthSquared >= best || acquiring && (MathF.Abs( d.x ) >= 144 || MathF.Abs( d.y ) >= 144)
				&& npc.WorldRotation.Forward.Dot( d.WithZ( 0 ) ) < 0 || !npc.Sees( obj ) ) return;
			chosen = obj;
			best = d.LengthSquared;
		}
		if ( !Simulation.IgnorePlayers )
			foreach ( var p in controllers ) if ( p.IsValid() ) Check( p.GameObject );
		best = MathF.Min( best, a.SearchRange * a.SearchRange );
		foreach ( var other in foreign ) if ( Eligible( other ) ) Check( other.GameObject );
		return chosen;
	}

	// DealDamageToPlayer: only a boss bullet that cost no health gets a second submission.
	static void ActorDamage( WolfEnemy shooter, IDamageable target, Vector3 point, int damage, bool bullet )
	{
		if ( damage <= 0 || target == null ) return;
		var source = shooter.GameObject;
		bool bossBullet = bullet && shooter.Actor.Boss;
		float before = bossBullet ? target.Health : 0;
		var hit = new DamageInfo( damage, source, source ) { Position = point };
		if ( bossBullet ) hit.Tags.Add( "bullet" );
		target.OnDamage( hit );
		if ( !bossBullet || damage < 2 || !shooter.IsValid() || target is not Component c ||
			!c.IsValid() || target.Health < before ) return;
		var retry = new DamageInfo( damage >> 1, source, source ) { Position = point };
		BlastTags( ref retry );
		target.OnDamage( retry );
	}

	static void BlastTags( ref DamageInfo hit )
	{
		hit.Tags.Add( "blast" );
		hit.Tags.Add( "airboat" );
	}

	static void ApplyActorHits( WolfEnemy shooter, IDamageable target, Vector3 point, int damage, int bonus )
	{
		if ( target == null ) return;
		var source = shooter.GameObject;
		ActorDamage( shooter, target, point, damage, !shooter.Actor.Dog && !shooter.Actor.Contact );
		if ( bonus > 0 && source.IsValid() && target is Component c && c.IsValid() && target.Health > 0 )
			target.OnDamage( new DamageInfo( bonus, source, source ) { Position = point } );
	}

	void FreeStep( WolfEnemy npc, int tics )
	{
		var a = npc.Actor;
		if ( a.Health <= 0 && !a.Ghost ) { a.Step( tics ); return; }
		npc.Fall( tics );
		if ( !npc.IsValid() || npc.GameObject.IsDestroyed || a.Health <= 0 && !a.Ghost ) return;
		if ( a.Health > 0 ) BroadcastHostility( npc );
		if ( !TargetAlive( npc.Focus ) )
		{
			if ( Simulation.IgnorePlayers && npc.Focus.IsValid() ) npc.HasMemory = false;
			npc.Focus = null;
		}
		if ( !a.Reacting && a.State is Mode.Chase or Mode.Stand && Time.Now >= npc.QueryAt )
		{
			npc.QueryAt = Time.Now + .05f;
			npc.Focus = FindFreeTarget( npc );
		}
		var target = npc.Focus;
		bool available = target.IsValid();
		var payload = a.Payload;
		bool fire = a.OrdinaryTick( tics, available, available );
		if ( !a.Engaged ) return;
		if ( !available )
		{
			if ( a.CanThink && npc.HasMemory ) npc.MoveFree( npc.LastSeen, tics, false );
			return;
		}
		var pos = target.WorldPosition;
		var delta = pos - npc.WorldPosition;
		bool visible = npc.Sees( target );
		if ( visible || !npc.HasMemory ) { npc.LastSeen = pos; npc.HasMemory = true; }
		if ( a.Contact )
		{
			if ( MathF.Abs( delta.x ) <= Tile && MathF.Abs( delta.y ) <= Tile )
				target.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( a.ContactDamage( tics ), npc.GameObject, npc.GameObject ) );
			else npc.MoveFree( npc.LastSeen, tics, false );
			return;
		}
		if ( fire )
		{
			if ( payload is { } kind )
			{
				for ( int i = 0; i < a.OrdinaryShots; i++ ) Launch( npc, target, kind );
				if ( kind != Missile.HeavyRocket ) return;
			}
			if ( !visible && !a.Dog ) return;
			Voice( a, a.AttackCue );
			var velocity = target.GetComponent<PlayerController>()?.Velocity ?? target.GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero;
			int tiles = npc.TileDistance( pos );
			int damage = a.OrdinaryDamage( tiles, velocity.WithZ( 0 ).Length > 250,
				MathF.Abs( delta.x ) <= 2 * Tile && MathF.Abs( delta.y ) <= 2 * Tile );
			if ( !a.Dog && VehicleBullet( npc, target, target.GetBounds().Center, damage ) ) return;
			ApplyActorHits( npc, target.GetComponentInParent<IDamageable>(), target.GetBounds().Center, visible ? damage : 0, a.CloseBonus( tiles ) );
			return;
		}
		if ( !a.CanThink ) return;
		if ( visible && !a.Dog && a.OrdinaryAttack( npc.TileDistance( pos ), delta.Length, tics, npc.RemainingMove ) ) return;
		npc.MoveFree( npc.LastSeen, tics, visible );
	}
}

public sealed partial class WolfEnemy
{
	[Property] public bool FromSpear { get; set; }
	[Property] public int Archetype { get; set; }
	internal GameObject Focus, Retaliation;
	internal bool HasMemory;
	internal float RemainingMove;
	Vector3 goal, groundSample;
	float vertical, checkFloor;
	bool checkedFloor, recoveryPossible;
	float recovered, motionTime;
	Vector3 motion;
	[ConVar( "wolf3d_npc_bsp_avoidance" )] public static bool Avoidance { get; set; } = true;

	bool QueueBehind( Vector3 pos, Vector3 dir, float distance, Vector3 size )
	{
		foreach ( var other in World.Enemies )
		{
			if ( other == this || !other.IsValid() || other.GameObject.IsDestroyed || other.Health <= 0 || Time.Now - other.motionTime > .25f ||
				other.motion.Dot( dir ) <= .5f ) continue;
			var d = other.WorldPosition - pos;
			if ( d.Dot( dir ) <= 0 ) continue;
			d -= dir * distance;
			var extent = other.GetComponent<BoxCollider>( true ).Scale;
			if ( MathF.Abs( d.x ) < (size.x + extent.x) / 2 && MathF.Abs( d.y ) < (size.y + extent.y) / 2 &&
				d.z < size.z && d.z > -extent.z ) return true;
		}
		return false;
	}

	void RecordMotion( Vector3 delta )
	{
		motion = delta.WithZ( 0 ).Normal;
		motionTime = Time.Now;
		WorldRotation = Rotation.LookAt( motion );
		Actor.Facing = (int)MathF.Floor( (WorldRotation.Yaw() - 180) / 45 + .5f ) & 7;
	}

	// bsp_source_movement.Route and PathChaseMoveNavmesh. Use the scene's
	// existing navmesh only after stalled local movement. Never add a second
	// agent/controller to the DOS actor. Retain at most one active route.
	IReadOnlyList<NavMeshPathPoint> navPoints;
	int navIndex;
	Vector3 navSample, navGoal, navProgress;
	float lastMove, sampleAt, stalledSince, progressSince, noPathUntil, repathAfter;

	internal void ForgetPath()
	{
		navPoints = null;
		navIndex = 0;
		stalledSince = sampleAt = lastMove = noPathUntil = 0;
	}

	bool TryRoute( Vector3 target, float budget )
	{
		if ( !Scene.NavMesh.IsEnabled )
		{
			ForgetPath();
			return false;
		}
		float now = Time.Now;
		var pos = WorldPosition;
		if ( now - lastMove > .15f ) sampleAt = stalledSince = 0;
		lastMove = now;
		if ( now >= sampleAt )
		{
			if ( sampleAt > 0 && (pos - navSample).WithZ( 0 ).LengthSquared < 36 )
			{
				if ( stalledSince == 0 ) stalledSince = now;
			}
			else stalledSince = 0;
			navSample = pos;
			sampleAt = now + .4f;
		}
		if ( navPoints == null && (stalledSince == 0 || now - stalledSince <= 1.2f) ) return false;
		float change = (target - navGoal).LengthSquared;
		if ( now < noPathUntil && change < 1 ) return false;
		if ( (pos - navProgress).LengthSquared > 16 ) { navProgress = pos; progressSince = now; }
		if ( navPoints == null || change > 1 || now - progressSince >= 1 && now >= repathAfter )
		{
			navGoal = target;
			navProgress = pos;
			progressSince = now;
			repathAfter = now + .5f;
			var result = Scene.NavMesh.CalculatePath( new CalculatePathRequest { Start = pos, Target = target } );
			if ( result.Status != NavMeshPathStatus.Complete || result.Points.Count == 0 )
			{
				navPoints = null;
				noPathUntil = now + 1;
				return false;
			}
			navPoints = result.Points;
			navIndex = navPoints.Count > 1 && (navPoints[0].Position - pos).LengthSquared <= 24 * 24 ? 1 : 0;
			noPathUntil = 0;
		}
		RemainingMove = recovered = 0;
		var waypoint = navIndex == navPoints.Count - 1 ? target : navPoints[navIndex].Position;
		var delta = (waypoint - pos).WithZ( 0 );
		if ( delta.LengthSquared <= 24 * 24 )
		{
			if ( ++navIndex >= navPoints.Count ) ForgetPath();
			return true;
		}
		var direction = AvoidObstacle( pos, delta.Normal );
		WorldPosition = SweptMove( pos, direction, budget );
		var moved = WorldPosition - pos;
		if ( moved.WithZ( 0 ).Length > .01f ) RecordMotion( moved );
		return true;
	}

	// bsp_source_movement.Recover rebases after one tile of actual travel.
	void Recover( Vector3 target, float budget )
	{
		var from = WorldPosition;
		var d = (target - from).WithZ( 0 );
		float amount = MathF.Min( budget, d.Length );
		if ( d.Length <= .03125f || amount <= 0 ) return;
		var dir = AvoidObstacle( from, d.Normal );
		var end = SweptMove( from, dir, amount );
		WorldPosition = end;
		var delta = (end - from).WithZ( 0 );
		if ( delta.Length > .01f )
		{
			RecordMotion( delta );
			recovered += delta.Length;
			if ( recovered < Tile ) return;
		}
		recovered = 0;
	}

	Vector3 AvoidObstacle( Vector3 from, Vector3 dir )
	{
		if ( Avoidance )
		{
			var size = GetComponent<BoxCollider>( true ).Scale;
			var bounds = new BBox( new Vector3( -size.x / 2, -size.y / 2, Math.Min( 20, size.z - 1 ) ), new Vector3( size.x / 2, size.y / 2, size.z ) );
			bool Blocked( int angle )
			{
				var tr = Scene.Trace.Box( bounds, from, from + Rotation.FromYaw( angle ) * dir * 30 )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				return tr.Hit && !tr.StartedSolid;
			}
			bool left = Blocked( -35 ), right = Blocked( 35 );
			if ( left != right ) dir = Rotation.FromYaw( left ? 18 : -18 ) * dir;
		}
		return dir;
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost || Actor != null ) return;
		// Only the floor's authored roster can claim a tile and preallocated drop.
		// Sandbox pastes properties before OnStart and may leave external IDs unresolved.
		if ( SpawnTile >= 0 && World.IsValid() && World.Enemies.Contains( this ) ) return;
		SpawnTile = -1;
		Loot = null;
		GameObject.Tags.Add( "removable" );
		if ( (uint)Archetype >= DosWorld.ProfileCount ) { GameObject.Destroy(); return; }
		World = WolfWorld.ForInventory( this, FromSpear );
		if ( !PlaceNpc() )
		{
			GameObject.Destroy();
			return;
		}
		World.PreparePortable();
		int dir = ((int)MathF.Floor( -WorldRotation.Yaw() / 90 + .5f ) * 2) & 7;
		World.BindFree( this, (4 - dir) & 7 );
	}

	internal bool RevivalClear()
	{
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			var d = p.WorldPosition - WorldPosition;
			if ( MathF.Abs( d.x ) <= Tile && MathF.Abs( d.y ) <= Tile && p.GetComponentInParent<IDamageable>() is { Health: > 0 } ) return false;
		}
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, Tile ) ) )
			if ( obj != GameObject && obj.GetComponentInParent<IDamageable>() is { Health: > 0 } ) return false;
		return true;
	}

	internal bool Sees( GameObject target ) => VisiblePoint( target, WorldPosition + Vector3.Up * ClassicMap.Height / 2, out _ );
	internal Vector3 AimPoint( GameObject target, Vector3 start )
	{
		VisiblePoint( target, start, out var point );
		return point;
	}

	bool VisiblePoint( GameObject target, Vector3 start, out Vector3 point )
	{
		var bounds = target.GetBounds();
		var size = bounds.Size;
		var center = bounds.Center;
		for ( int i = 0; i < 8; i++ )
		{
			point = i switch
			{
				1 => target.GetComponent<PlayerController>()?.EyePosition ?? center + Vector3.Up * (.4f * size.z),
				2 => center + Vector3.Up * (.25f * size.z),
				3 => center - Vector3.Up * (.25f * size.z),
				4 => center + Vector3.Forward * (.4f * size.x),
				5 => center - Vector3.Forward * (.4f * size.x),
				6 => center + Vector3.Left * (.4f * size.y),
				7 => center - Vector3.Left * (.4f * size.y),
				_ => center
			};
			var tr = Scene.Trace.Ray( start, point ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger", "wolfactor" ).Run();
			if ( !tr.Hit && !tr.StartedSolid ) return true;
		}
		point = center;
		return false;
	}

	internal void Fall( int tics )
	{
		var pos = WorldPosition;
		if ( checkedFloor && pos == groundSample && Time.Now < checkFloor ) return;
		var tr = Scene.Trace.Ray( pos + Vector3.Up * 18, pos + Vector3.Down * 16384 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "wolfactor", "player" ).Run();
		float dt = tics / 70f;
		vertical -= 600 * dt;
		float z = pos.z + vertical * dt;
		checkedFloor = tr.Hit && (pos.z - tr.EndPosition.z <= 10 || z <= tr.EndPosition.z);
		if ( checkedFloor ) { z = tr.EndPosition.z; vertical = 0; checkFloor = Time.Now + 1; }
		WorldPosition = groundSample = pos.WithZ( z );
		if ( z < -16000 ) GameObject.Destroy();
	}

	internal int TileDistance( Vector3 target )
	{
		var d = target - (RemainingMove > 0 ? goal : WorldPosition);
		return Math.Max( Math.Abs( (int)MathF.Floor( d.x / Tile + .5f ) ), Math.Abs( (int)MathF.Floor( d.y / Tile + .5f ) ) );
	}

	bool Segment( Vector3 from, Vector3 delta, bool probe, out Vector3 end )
	{
		var box = GetComponent<BoxCollider>( true );
		var half = box.Scale * .5f;
		var hull = new BBox( new Vector3( -half.x, -half.y, 2 ), new Vector3( half.x, half.y, box.Scale.z ) );
		SceneTraceResult Sweep( Vector3 a, Vector3 b )
		{
			var tr = Scene.Trace.Box( hull, a, b ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
			if ( probe ) tr = tr.WithoutTags( "player" );
			return tr.Run();
		}
		end = from + delta;
		var direct = Sweep( from, end );
		if ( direct.Hit || direct.StartedSolid )
		{
			if ( direct.GameObject.IsValid() && direct.GameObject.GetComponent<SlidingDoor>() is { } door &&
				!Actor.Dog && !Actor.Fake && delta.x * delta.y == 0 ) { door.Open(); waitingOnDoor = true; return false; }
			var up = Sweep( from, from + Vector3.Up * 18 );
			if ( up.StartedSolid ) return false;
			var across = Sweep( up.EndPosition, up.EndPosition + delta );
			if ( across.StartedSolid || across.Hit ) return false;
			var down = Sweep( across.EndPosition, across.EndPosition + Vector3.Down * 28 );
			if ( !down.Hit || down.StartedSolid || down.Normal.z < .7f ) return false;
			end = down.EndPosition + Vector3.Up * 2;
		}
		var floor = Scene.Trace.Ray( end + Vector3.Up * 2, end + Vector3.Down * 72 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "wolfactor", "player" ).Run();
		if ( !floor.Hit ) return false;
		if ( probe )
			foreach ( var other in World.Enemies )
			{
				if ( other == this || !other.IsValid() || other.GameObject.IsDestroyed || other.Health <= 0 || other.RemainingMove <= 0 ) continue;
				var d = end - other.goal;
				var extent = other.GetComponent<BoxCollider>( true ).Scale;
				if ( MathF.Abs( d.x ) < half.x + extent.x / 2 && MathF.Abs( d.y ) < half.y + extent.y / 2 &&
					d.z < extent.z && d.z > -box.Scale.z ) return false;
			}
		return true;
	}

	internal bool ProbeDirection( int x, int y )
	{
		var pos = WorldPosition;
		for ( int step = 0; step < 12; step++ )
		{
			if ( !Segment( pos, new Vector3( x, y, 0 ) * 8, true, out pos ) ) return false;
			recoveryPossible = true;
		}
		return true;
	}

	internal void MoveFree( Vector3 target, int tics, bool sight )
	{
		var a = Actor;
		float budget = a.Speed * Tile * tics / F;
		if ( TryRoute( target, budget ) ) return;
		if ( recovered > 0 ) { Recover( target, budget ); return; }
		recoveryPossible = false;
		bool run = a.Runner && TileDistance( target ) < 4;
		while ( budget > 0 )
		{
			var pos = WorldPosition;
			if ( RemainingMove <= 0 )
			{
				var d = (target - pos) / Tile;
				bool flee = run && a.Dir != 8;
				a.SelectDirection( (int)MathF.Floor( d.x + .5f ), (int)MathF.Floor( d.y + .5f ),
					!flee && (a.Dog || a.Fake || sight), flee );
				if ( a.Dir == 8 )
				{
					if ( a.Dog && sight && MathF.Max( MathF.Abs( d.x ), MathF.Abs( d.y ) ) <= 1 ) a.OrdinaryAttack( 1, 0, tics );
					else if ( recoveryPossible ) Recover( target, budget );
					return;
				}
				var (x, y) = DosWorld.Actor.Direction( a.Dir );
				goal = pos + new Vector3( x, y, 0 ) * Tile;
				RemainingMove = Tile;
			}
			var delta = target - pos;
			if ( a.Dog && sight && MathF.Max( MathF.Abs( delta.x ), MathF.Abs( delta.y ) ) - budget <= Tile )
			{
				a.OrdinaryAttack( 1, 0, tics );
				return;
			}
			var (dx, dy) = DosWorld.Actor.Direction( a.Dir );
			float amount = MathF.Min( MathF.Min( budget, RemainingMove ), 8 );
			var heading = new Vector3( dx, dy, 0 );
			if ( QueueBehind( pos, heading, amount, GetComponent<BoxCollider>( true ).Scale ) ) return;
			waitingOnDoor = false;
			if ( !Segment( pos, heading * amount, false, out var next ) )
			{
				if ( !waitingOnDoor ) RemainingMove = 0;
				return;
			}
			WorldPosition = next;
			RecordMotion( next - pos );
			RemainingMove -= amount;
			budget -= amount;
		}
	}
}

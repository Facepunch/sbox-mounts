using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Npcs;
using static Wolf3D.ClassicMap;
using static Wolf3D.DosWorld;

namespace Wolf3D;

// Native equivalent of gmWolf3d's NPC relationship bridge. Only the host needs
// an entry in NpcSystem. The mounted actor owns movement, hits and death.
public sealed class WolfNpcTarget : BaseNpc
{
	internal WolfEnemy Enemy;
	internal Sandbox.Npcs.Layers.AnimationLayer AddedLayer;
	protected override void Think() { }
	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		hit.Cancelled = true;
		if ( Enemy.IsValid() ) ((IDamageable)Enemy).OnDamage( hit.DamageInfo );
	}
}

public sealed partial class WolfWorld
{
	// GetThirdPartyTargets: one scene snapshot per second, excluding Wolf's
	// own NPC identities. Recheck validity and life on every use.
	readonly List<BaseNpc> foreign = [];
	float scanAt;
	IDisposable beforeUpdate, beforeFixed;
	int listenerCount = -1;

	// PostEntityFireBullets in Lua is independent of GetThirdPartyTargets.
	// Sandbox posts only to the holder. Bind before AI can fire, even while
	// the one-second targeting snapshot is still empty.
	void StartHearing()
	{
		beforeUpdate = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -100, BindShooters, nameof( WolfWorld ), nameof( BindShooters ) );
		beforeFixed = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, -100, BindShooters, nameof( WolfWorld ), nameof( BindShooters ) );
		BindShooters();
	}

	internal void InvalidateShooters() => listenerCount = -1;

	void BindShooters()
	{
		if ( !Active || !Networking.IsHost ) return;
		var npcs = Scene.GetSystem<NpcSystem>().Npcs;
		if ( npcs.Count == listenerCount ) return;
		listenerCount = npcs.Count;
		foreach ( var npc in npcs )
			if ( npc.IsValid() && npc is not WolfNpcTarget )
				WolfGunfireListener.Attach( npc.GameObject, this );
	}

	internal static bool Eligible( BaseNpc n ) => n.IsValid() && n is not WolfNpcTarget &&
		n.Active && n.Health > 0 && !n.Tags.Has( "notarget" );

	void DiscoverNpcs()
	{
		if ( Time.Now < scanAt ) return;
		scanAt = Time.Now + 1;
		foreach ( var old in foreign )
			if ( old.IsValid() && !Eligible( old ) ) ClearHostility( old );
		foreign.Clear();
		Scene.GetAll( foreign );
		for ( int i = foreign.Count - 1; i >= 0; i-- )
		{
			var npc = foreign[i];
			if ( !Eligible( npc ) ) foreign.RemoveAt( i );
		}
	}

	void ClearHostility( BaseNpc npc )
	{
		foreach ( var wolf in Enemies )
			if ( wolf.IsValid() && wolf.Identity.IsValid() ) npc.ClearRelationship( wolf.GameObject );
	}

	internal void ReleaseIdentity( WolfEnemy wolf )
	{
		if ( !wolf.Identity.IsValid() ) return;
		foreach ( var npc in foreign )
			if ( npc.IsValid() ) npc.ClearRelationship( wolf.GameObject );
		var layer = wolf.Identity.AddedLayer;
		wolf.Identity.Enemy = null;
		wolf.Identity.Destroy();
		if ( layer.IsValid() ) layer.Destroy();
		wolf.Identity = null;
	}

	void EnsureIdentity( WolfEnemy wolf )
	{
		if ( !wolf.Identity.IsValid() )
		{
			var existing = wolf.GetComponent<Sandbox.Npcs.Layers.AnimationLayer>( true );
			var identity = wolf.GameObject.AddComponent<WolfNpcTarget>( false );
			identity.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotCloned | ComponentFlags.NotNetworked;
			identity.Enemy = wolf;
			identity.Faction = "wolf3d";
			identity.DisplayName = DosWorld.Profile( wolf.Actor.Type ).Name;
			identity.EyeHeight = wolf.GetComponent<BoxCollider>( true ).Scale.z / 2;
			// BaseNpc.Health below one starts native death and destroys the
			// shared GameObject. Only WolfEnemy owns death and corpse lifetime.
			identity.MaxHealth = identity.Health = Math.Max( 1, wolf.Health );
			wolf.Identity = identity;
			identity.Enabled = true;
			if ( !existing.IsValid() )
			{
				identity.AddedLayer = wolf.GetComponent<Sandbox.Npcs.Layers.AnimationLayer>( true );
				if ( identity.AddedLayer.IsValid() ) identity.AddedLayer.Flags |= identity.Flags;
			}
			wolf.RelationshipAt = 0;
		}
	}

	internal void NotifyDeath( WolfEnemy wolf, in DamageInfo hit, GameObject source )
	{
		// Sandbox resolves victim, feed and stats synchronously via BaseNpc.
		// Never run BaseNpc damage, ragdoll or destruction on the DOS actor.
		try
		{
			EnsureIdentity( wolf );
			var death = new IDamageable.DeathEvent { Victim = wolf.GameObject, DamageInfo = hit, Instigator = source };
			Scene.RunEvent<IDamageable.IEvents>( x => x.OnDied( death ) );
		}
		finally { ReleaseIdentity( wolf ); }
	}

	void BroadcastHostility( WolfEnemy wolf )
	{
		if ( foreign.Count == 0 ) { ReleaseIdentity( wolf ); return; }
		EnsureIdentity( wolf );
		if ( Time.Now < wolf.RelationshipAt ) return;
		wolf.RelationshipAt = Time.Now + 3;
		foreach ( var npc in foreign )
		{
			if ( !Eligible( npc ) ) continue;
			int priority = Actor.Hostility( npc.WorldPosition.Distance( wolf.WorldPosition ) );
			npc.SetRelationship( wolf.GameObject, Disposition.Hostile, priority );
		}
	}

	// HasLineOfSight on native maps uses two points 32 units above the feet.
	// Other DOS actors don't screen the ray. Sandbox props and doors do.
	bool ClearSight( WolfEnemy wolf, Component candidate )
	{
		var up = Vector3.Up * 32;
		var tr = Scene.Trace.Ray( wolf.WorldPosition + up, candidate.WorldPosition + up )
			.IgnoreGameObjectHierarchy( wolf.GameObject ).WithoutTags( "trigger", "wolfactor" ).Run();
		return !tr.Hit || tr.GameObject == candidate.GameObject ||
			tr.GameObject.IsValid() && tr.GameObject.GetComponentInParent<BaseNpc>() == candidate;
	}

	BaseNpc FindForeign( WolfEnemy wolf, out bool preferPlayer )
	{
		preferPlayer = false;
		float best = wolf.Actor.SearchRange;
		best *= best;
		BaseNpc chosen = null;
		foreach ( var npc in foreign )
		{
			if ( !Eligible( npc ) || Index( npc.WorldPosition ) < 0 ) continue;
			float d = (npc.WorldPosition - wolf.WorldPosition).LengthSquared;
			if ( d >= best || !ClearSight( wolf, npc ) ) continue;
			best = d;
			chosen = npc;
		}
		if ( Simulation.IgnorePlayers ) return chosen;
		if ( !chosen.IsValid() && !wolf.Actor.Physical ) return null;
		// FindEnemy scans players first and replaces only on a strict improvement.
		foreach ( var p in controllers )
			if ( p.IsValid() && (p.WorldPosition - wolf.WorldPosition).LengthSquared <= best && ClearSight( wolf, p ) )
			{ preferPlayer = true; return null; }
		return chosen;
	}

	internal void Retaliate( WolfEnemy wolf, GameObject source )
	{
		if ( !source.IsValid() ) return;
		if ( wolf.Actor.Free ) { wolf.Retaliation = source; return; }
		if ( wolf.Actor.Engaged ) return;
		var attacker = source.GetComponentInParent<BaseNpc>();
		if ( !Eligible( attacker ) ) return;
		wolf.Opponent = attacker;
		wolf.LastSeen = attacker.WorldPosition;
		wolf.Actor.PhysicalPosition( wolf.Actor.X, wolf.Actor.Y );
	}

	bool ForeignStep( WolfEnemy wolf, int tics )
	{
		var a = wolf.Actor;
		if ( a.Health <= 0 && !a.Ghost ) return false;
		if ( a.Health > 0 ) BroadcastHostility( wolf );
		if ( !a.Physical && (foreign.Count == 0 || Time.Now < wolf.QueryAt) ) return false;
		wolf.QueryAt = Time.Now + 0.1f;
		var other = FindForeign( wolf, out bool preferPlayer );
		if ( !a.Physical )
		{
			if ( !other.IsValid() ) return false;
			// A rejected sight query must not strand a patrolling guard.
			if ( !a.Engaged && !FacingTarget( a, other.WorldPosition - wolf.WorldPosition ) ) return false;
		}
		if ( !a.Physical ) a.PhysicalPosition( a.X, a.Y );
		if ( preferPlayer || !Eligible( wolf.Opponent ) ) wolf.Opponent = null;
		if ( other.IsValid() )
		{
			wolf.Opponent = other;
			wolf.LastSeen = other.WorldPosition;
			wolf.Route?.Clear();
		}
		var delta = wolf.LastSeen - wolf.WorldPosition;
		bool noticed = other.IsValid() && FacingTarget( a, delta );
		var payload = a.Payload;
		bool fire = a.OrdinaryTick( tics, noticed, wolf.Opponent.IsValid() );
		if ( a.Reacting ) return true;
		if ( !a.Engaged && !noticed ) wolf.Opponent = null;
		if ( !other.IsValid() && a.State is not (Mode.Shoot or Mode.Pain) )
		{
			if ( wolf.Opponent.IsValid() && a.Engaged && wolf.FollowMemory( tics ) ) return true;
			wolf.Opponent = null;
			wolf.Route?.Clear();
			var center = WorldPosition + new Vector3( (63 - a.Tile % 64 + 0.5f) * Tile, (a.Tile / 64 + 0.5f) * Tile, 2 );
			if ( wolf.Approach( center, tics, false ) ) a.ResumeGrid();
			return true;
		}
		if ( !other.IsValid() || !a.Engaged ) return true;
		a.Facing = ((int)MathF.Round( (delta.EulerAngles.yaw - 180) / 45 ) + 8) & 7;
		int tile = Index( other.WorldPosition );
		if ( tile < 0 ) return true;
		if ( a.Contact )
		{
			if ( MathF.Abs( delta.x ) < Tile && MathF.Abs( delta.y ) < Tile )
			{
				int contact = a.ContactDamage( tics );
				if ( contact > 0 ) ((IDamageable)other).OnDamage( new DamageInfo( contact, wolf.GameObject, wolf.GameObject )
				{ Position = other.WorldPosition } );
			}
			else wolf.Approach( wolf.LastSeen, tics, true );
			return true;
		}
		int d = Math.Max( Math.Abs( tile % 64 - a.Tile % 64 ), Math.Abs( tile / 64 - a.Tile / 64 ) );
		if ( fire )
		{
			if ( payload is { } shot )
			{
				for ( int i = 0; i < a.OrdinaryShots; i++ ) Launch( wolf, other.GameObject, shot );
				if ( shot != Missile.HeavyRocket ) return true;
			}
			Voice( a, a.AttackCue );
			var body = other.GetComponent<Rigidbody>();
			bool running = body.IsValid() && body.Velocity.WithZ( 0 ).Length > 250;
			int damage = a.OrdinaryDamage( d, running, MathF.Abs( delta.x ) <= 2 * Tile && MathF.Abs( delta.y ) <= 2 * Tile );
			if ( !a.Dog && VehicleBullet( wolf, other.GameObject, other.GameObject.GetBounds().Center, damage ) ) return true;
			ApplyActorHits( wolf, other, other.WorldPosition + Vector3.Up * 32, damage, a.CloseBonus( d ) );
			return true;
		}
		if ( a.State == Mode.Chase && !a.OrdinaryAttack( d, delta.Length, tics ) && delta.Length > 80 )
			wolf.Approach( wolf.LastSeen, tics, a.Dog );
		return true;
	}

	static bool FacingTarget( Actor a, Vector3 delta ) =>
		MathF.Abs( delta.x ) < 144 && MathF.Abs( delta.y ) < 144 ||
		Vector3.Dot( Rotation.FromYaw( 180 + a.Facing * 45 ).Forward, delta.WithZ( 0 ) ) >= 0;
}

public sealed partial class WolfEnemy
{
	internal WolfNpcTarget Identity;
	internal BaseNpc Opponent;
	internal Vector3 LastSeen;
	internal float QueryAt, RelationshipAt;
	internal List<int> Route;
	Vector3 progress;
	float progressAt, repathAt;
	bool waitingOnDoor;
	Vector3 sticky, prior;
	float stickyUntil, dodgeUntil, dodgeAngle;

	internal bool FollowMemory( int tics )
	{
		int goal = World.Index( LastSeen );
		if ( goal < 0 || Actor.Tile == goal ) return false;
		if ( (WorldPosition - progress).WithZ( 0 ).LengthSquared >= 16 )
		{
			progress = WorldPosition;
			progressAt = Time.Now;
		}
		Route ??= [];
		if ( Route.Count == 0 || Route[0] != goal ||
			(!waitingOnDoor && Time.Now - progressAt >= 1 && Time.Now >= repathAt) )
		{
			repathAt = Time.Now + 0.5f;
			if ( !World.Simulation.FindPath( Actor, goal, Route ) || Route.Count == 0 ) return false;
		}
		int next = Route[^1];
		var waypoint = World.WorldPosition + new Vector3( (63 - next % 64 + 0.5f) * Tile, (next / 64 + 0.5f) * Tile, 2 );
		if ( (waypoint - WorldPosition).WithZ( 0 ).LengthSquared <= 1 ) Route.RemoveAt( Route.Count - 1 );
		else Approach( waypoint, tics, false );
		return Route.Count > 0;
	}

	// ChaseMove / MoveWithActorBlockingSwept. Each substep is at most half
	// DEFAULT_HALFWIDTH. Native hull traces include loose props and other actors.
	internal bool Approach( Vector3 goal, int tics, bool dodge )
	{
		var pos = WorldPosition;
		var delta = (goal - pos).WithZ( 0 );
		if ( delta.Length <= 0.001f ) return true;
		var dir = delta.Normal;
		if ( dodge )
		{
			if ( Time.Now >= dodgeUntil )
			{
				dodgeUntil = Time.Now + 0.4f;
				dodgeAngle = Game.Random.Float( -50, 50 );
			}
			dir = Rotation.FromYaw( dodgeAngle ) * dir;
		}
		float speed = Actor.Dog || Actor.Ghost ? 264 : 90;
		if ( Actor.Engaged ) speed *= Actor.ChaseMultiplier;
		float left = Math.Min( delta.Length, speed * tics / 70 );
		pos = SweptMove( pos, dir, left );
		var p = pos - World.WorldPosition;
		Actor.PhysicalPosition( (int)Math.Round( (64 - p.x / (double)Tile) * F ), (int)Math.Round( p.y / (double)Tile * F ) );
		return (pos - goal).WithZ( 0 ).Length <= 0.001f;
	}

	Vector3 SweptMove( Vector3 pos, Vector3 dir, float left )
	{
		var box = GetComponent<BoxCollider>( true );
		waitingOnDoor = false;
		while ( left > 0 )
		{
			float step = Math.Min( 8, left );
			left -= step;
			if ( Actor.Free && QueueBehind( pos, dir, step, box.Scale ) ) break;
			bool waiting = false;
			bool Try( Vector3 heading, bool commit )
			{
				if ( waiting || heading.LengthSquared == 0 ) return false;
				var end = pos + heading * step;
				if ( Actor.Free )
				{
					if ( !Segment( pos, heading * step, false, out end ) )
					{
						waiting = waitingOnDoor;
						return false;
					}
				}
				else
				{
					if ( World.Index( end ) < 0 ) return false;
					var tr = Scene.Trace.Box( box.Scale - Vector3.Up * 2, pos + box.Center, end + box.Center )
						.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
					if ( tr.StartedSolid || tr.Hit )
					{
						if ( tr.GameObject.IsValid() && tr.GameObject.GetComponent<SlidingDoor>() is { } door )
						{ door.Open(); waiting = waitingOnDoor = true; }
						return false;
					}
				}
				pos = end;
				prior = heading;
				if ( commit ) { sticky = heading; stickyUntil = Time.Now + 0.75f; }
				return true;
			}
			if ( navPoints == null && Time.Now < stickyUntil && Vector3.Dot( sticky, dir ) >= (Actor.Free ? .5f : 0) && Try( sticky, false ) ) continue;
			sticky = default;
			if ( Try( dir, false ) || Try( new Vector3( dir.x, 0, 0 ), true ) || Try( new Vector3( 0, dir.y, 0 ), true ) ||
				Try( prior, true ) ) continue;
			if ( waiting ) break;
			int sign = Game.Random.Int( 0, 1 ) == 0 ? 1 : -1;
			bool moved = false;
			for ( int angle = 45; angle <= 135 && !moved; angle += 45 )
				moved = Try( Rotation.FromYaw( angle * sign ) * dir, true ) || Try( Rotation.FromYaw( -angle * sign ) * dir, true );
			if ( !moved && !Try( -dir, false ) ) { prior = default; break; }
		}
		return pos;
	}
}

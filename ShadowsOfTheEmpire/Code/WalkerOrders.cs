using Sandbox;
using Sandbox.Npcs;
using System;

namespace ShadowsOfTheEmpire;

// Host-only, one per menu walker. Campaign actors and the flight range never
// participate. Contacts are positions, not permission to target through cover.
internal sealed class WalkerOrders
{
	readonly Component owner;
	readonly bool heavy;
	readonly Vector3 home;
	readonly WalkerRoute route;
	WalkerOrders leader, near, far, wing;
	GroundContact infantry;
	float transmitAt;

	internal void Receive( GroundContact report )
	{
		if ( !Enemy.IsValid() && Eligible( report.Enemy ) ) infantry = report;
	}
	bool ignoredLastStep;
	float regroup, remember, nextPatrol, flankUntil, sampleTime, hitUntil;
	NpcClock clock;
	int scan;
	internal bool Large { get; private set; }
	internal void Rebind( LevelData.Zone[] zones ) => route.Zones = zones;
	Vector3 patrol, contact, sampled, velocity, aimPoint, alert, firingPosition;
	int flank;
	bool high, held;
	internal Component Enemy { get; private set; }
	internal bool Moving { get; private set; }
	internal Vector3 TravelDirection => route.TravelDirection;
	internal float PivotRate => route.PivotRate;
	// Turn the head toward the intercept for large crossing targets. Keep
	// range, body steering and visibility tied to the actual target.
	internal Vector3 TrackingPoint( Vector3 origin ) => Large ? aimPoint + Lead( aimPoint - origin ) : aimPoint;
	internal Vector3 Point => aimPoint;
	internal Vector3 Heading => owner.WorldRotation * Vector3.Left;
	Vector3 Position => owner.WorldPosition;
	bool Live => owner.IsValid() && owner.Active && !owner.Tags.Has( "xizor" ) &&
		(owner is HothWalker h ? h.Health > 0 && h.Orders == this :
		owner is EchoWalker e && e.Health > 0 && e.State is not (3 or 4) && e.Orders == this);

	internal WalkerOrders( Component actor, LevelData.Zone[] zones )
	{
		owner = actor;
		heavy = actor is HothWalker;
		home = actor.WorldPosition;
		route = new WalkerRoute( actor, zones, heavy );
		flank = Game.Random.Float() < .5f ? -1 : 1;
		regroup = Time.Now + Game.Random.Float( 0, .35f );
	}

	void Leave()
	{
		if ( leader == null ) return;
		if ( leader.near == this ) leader.near = null;
		if ( leader.far == this ) leader.far = null;
		if ( leader.wing == this ) leader.wing = null;
		leader = null;
	}

	internal void Clear()
	{
		infantry = default;
		transmitAt = 0;
		Leave();
		near?.Leave();
		far?.Leave();
		wing?.Leave();
		Enemy = null;
		velocity = default;
		remember = hitUntil = regroup = nextPatrol = flankUntil = 0;
		scan = 0;
		clock = default;
		Large = held = Moving = false;
		route.Reset();
	}

	// Stable, bidirectional reservations. A heavy pair can each have two
	// escorts. A scout pair can split when a heavy becomes available.
	void Group()
	{
		if ( leader != null && (!leader.Live || (leader.Position - Position).Length > 8500) ) Leave();
		if ( Time.Now < regroup ) return;
		regroup = Time.Now + .85f;
		if ( leader?.heavy == true || (heavy && wing != null) ) return;
		WalkerOrders best = null;
		float distance = 6000;
		foreach ( var actor in owner.Scene.GetAllComponents<HothWalker>() )
		{
			var other = actor.Orders;
			if ( other == null || other == this || !other.Live ) continue;
			if ( heavy ? other.leader != null || other.wing != null : other.near != null && other.far != null ) continue;
			float d = (other.Position - Position).Length;
			if ( d >= distance ) continue;
			best = other;
			distance = d;
		}
		if ( best != null )
		{
			Leave();
			wing?.Leave();
			leader = best;
			if ( heavy ) best.wing = this;
			else if ( best.near == null ) { best.near = this; flank = 1; }
			else { best.far = this; flank = -1; }
			return;
		}
		if ( heavy || leader != null || wing != null ) return;
		foreach ( var actor in owner.Scene.GetAllComponents<EchoWalker>() )
		{
			var other = actor.Orders;
			if ( other == null || other == this || !other.Live || other.leader != null || other.wing != null ) continue;
			float d = (other.Position - Position).Length;
			if ( d >= distance ) continue;
			best = other;
			distance = d;
		}
		if ( best == null ) return;
		leader = best;
		best.wing = this;
		flank = -best.flank;
	}

	void Report( Vector3 point )
	{
		if ( !Live || Enemy.IsValid() ) return;
		contact = point;
		remember = Time.Now + 4;
	}

	void Inform( Vector3 point )
	{
		var group = leader ?? this;
		if ( group != this ) group.Report( point );
		if ( group.near != this ) group.near?.Report( point );
		if ( group.far != this ) group.far?.Report( point );
		if ( group.wing != this ) group.wing?.Report( point );
	}

	bool Eligible( Component actor ) => ImperialTargets.Hostile( actor, owner ) &&
		!(actor is BaseNpc npc && npc.Faction == Factions.Citizen);
	static bool Vehicle( Component actor ) => actor is Outrider or Snowspeeder or Swoop;
	static bool LargeTarget( Component actor )
	{
		if ( Vehicle( actor ) ) return true;
		if ( actor.GetComponent<PlayerController>().IsValid() ) return false;
		var size = actor.GetComponent<BoxCollider>() is {} hull
			? hull.Scale * hull.WorldScale : actor.GameObject.GetBounds().Size;
		return size.z >= 128 || Math.Min( size.x, size.y ) >= 80;
	}
	static Vector3 Upper( Component actor, Vector3 center )
	{
		float height = center.z - actor.WorldPosition.z;
		return center + Vector3.Up * Math.Clamp( height * .55f, 0, 25 );
	}

	internal void Attacked( GameObject attacker )
	{
		if ( !attacker.IsValid() || attacker.GetComponentInParent<Component.IDamageable>() is not Component actor ||
			!Eligible( actor ) ) return;
		alert = ImperialTargets.Center( actor );
		hitUntil = Time.Now + 3;
		Report( alert );
		scan = 0;
	}

	bool ClearShot( Vector3 from, Component enemy, Vector3 point )
	{
		var tr = owner.Scene.Trace.Ray( from, point ).IgnoreGameObjectHierarchy( owner.GameObject ).Run();
		return !tr.StartedSolid && (!tr.Hit || ImperialTargets.BelongsTo( tr.GameObject, enemy ));
	}

	void Scan( Vector3 eye )
	{
		Component chosen = null;
		float best = float.PositiveInfinity;
		bool upper = false;
		Vector3 selected = default;
		foreach ( var receiver in owner.Scene.GetAllComponents<Component.IDamageable>() )
		{
			if ( receiver is not Component actor || !Eligible( actor ) ) continue;
			var point = ImperialTargets.Center( actor );
			float distance = (point - eye).Length;
			float limit = heavy ? 12000 : 7400;
			if ( distance < 1 || distance > limit || (distance == limit && actor != Enemy) ) continue;
			float score = distance * (actor == Enemy ? .72f : 1);
			if ( Vehicle( actor ) && heavy ) score *= .65f;
			if ( Time.Now < hitUntil && (alert - point).Length < 300 ) score *= .5f;
			if ( heavy && distance < 1250 && near != null ) score *= 2;
			if ( score >= best ) continue;
			bool blocked = !ClearShot( eye, actor, point );
			if ( blocked && (Vehicle( actor ) || !ClearShot( eye, actor, Upper( actor, point ) )) ) continue;
			best = score;
			chosen = actor;
			selected = point;
			upper = blocked;
		}
		if ( Enemy != chosen )
		{
			held = false;
			flankUntil = 0;
			velocity = default;
			Large = chosen.IsValid() && LargeTarget( chosen );
		}
		else if ( chosen.IsValid() && Time.Now > sampleTime )
		{
			var measured = (selected - sampled) / (Time.Now - sampleTime);
			velocity = measured.Length <= (Large ? 4800 : 650) ? Vector3.Lerp( velocity, measured, .65f ) : default;
		}
		Enemy = chosen;
		high = upper;
		sampleTime = Time.Now;
		sampled = selected;
		if ( chosen.IsValid() )
		{
			contact = selected;
			remember = Time.Now + 4;
			Inform( contact );
			infantry = default;
			if ( Time.Now >= transmitAt )
			{
				transmitAt = Time.Now + .75f;
				GroundContact.Send( owner, chosen, selected );
			}
		}
	}

	Vector3 Formation()
	{
		var f = leader.Heading.WithZ( 0 ).Normal;
		var left = Vector3.Cross( Vector3.Up, f );
		if ( heavy ) return leader.Position + left * 1900;
		if ( !leader.heavy ) return leader.Position + left * (flank * 460) - f * 220;
		return leader.Position + left * (flank * (leader.near == this ? 1450 : 2800)) + f * 900;
	}

	Vector3 Goal( out Vector3 face, out bool stop, out bool retreat )
	{
		retreat = false;
		stop = false;
		face = Heading;
		bool escort = leader != null;
		var station = escort ? Formation() : Position;
		float separation = (station - Position).WithZ( 0 ).Length;
		if ( escort && separation > (heavy ? 3200 : 3900) && !Enemy.IsValid() ) return station;
		if ( Enemy.IsValid() )
		{
			var delta = (aimPoint - Position).WithZ( 0 );
			float range = delta.Length;
			face = range > 1 ? delta.Normal : Heading;
			float low = heavy ? 1550 : 320;
			float max = heavy ? 5600 : 1650;
			if ( range < low )
			{
				retreat = true;
				held = false;
				return Position - face * (low * 1.4f - range);
			}
			if ( held ? range > max * 1.2f : range > max )
			{
				held = false;
				var side = Vector3.Cross( Vector3.Up, face );
				float offset = heavy ? (escort ? 1000 : 0) : flank * Math.Min( 680, range * .22f );
				return aimPoint - face * (max * .65f) + side * offset;
			}
			held = true;
			if ( Time.Now < flankUntil && (firingPosition - Position).WithZ( 0 ).Length > (heavy ? 100 : 45) )
				return firingPosition;
			stop = true;
			return Position;
		}
		if ( Time.Now < remember )
		{
			var delta = (contact - Position).WithZ( 0 );
			if ( delta.Length > (heavy ? 800 : 180) )
				return contact + Vector3.Cross( Vector3.Up, delta.Normal ) * (flank * (heavy ? 500 : 140));
			remember = 0;
		}
		if ( infantry.Enemy.IsValid() && (infantry.Point - Position).WithZ( 0 ).Length > (heavy ? 800 : 180) )
			return infantry.Point;
		if ( escort )
		{
			face = leader.Heading;
			stop = separation < (heavy ? 400 : 170);
			return station;
		}
		if ( Time.Now >= nextPatrol || (patrol - Position).WithZ( 0 ).Length < 180 )
		{
			float radius = heavy ? 3600 : 1800;
			var radial = (Position - home).WithZ( 0 );
			var dir = radial.Length > radius ? -radial.Normal : Heading;
			patrol = Position + Rotation.FromYaw( Game.Random.Float( -50, 50 ) ) * dir * radius;
			nextPatrol = Time.Now + (heavy ? 32 : 24);
		}
		return patrol;
	}

	internal void Think( Vector3 eye, float dt, bool tethered = false )
	{
		if ( !Live ) { Clear(); return; }
		Group();
		if ( infantry.Enemy != null ) infantry.Current( owner );
		bool ignore = ImperialTargets.IgnorePlayers;
		if ( ignore && !ignoredLastStep ) remember = hitUntil = flankUntil = 0;
		ignoredLastStep = ignore;
		if ( Enemy != null && !Eligible( Enemy ) )
		{
			Enemy = null;
			remember = scan = 0;
			Large = held = false;
			flankUntil = 0;
			velocity = default;
		}
		scan -= clock.Steps( dt );
		if ( scan <= 0 )
		{
			scan = 8 + scan % 8;
			Scan( eye );
		}
		if ( Enemy.IsValid() )
		{
			aimPoint = ImperialTargets.Center( Enemy );
			if ( high ) aimPoint = Upper( Enemy, aimPoint );
		}
		var goal = Goal( out var face, out bool stop, out var retreat );
		Moving = route.Steer( goal, face, stop, retreat, dt, tethered );
	}

	// Signed direction of the step accepted by the ground and hull checks.
	internal int Advance( float distance ) => Moving ? route.Advance( distance ) : 0;

	// Try the assigned flank first. The route still validates every step.
	void FindLane( Vector3 muzzle )
	{
		if ( Time.Now < flankUntil ) return;
		var side = Vector3.Cross( Vector3.Up, Heading ) * flank;
		for ( int i = 0; i < 4; i++ )
		{
			var offset = side * ((i & 1) == 0 ? 1 : -1) * (heavy ? 400 : 140) * (1 + i / 2);
			if ( !ClearShot( muzzle + offset, Enemy, aimPoint ) || !route.Supported( Position + offset ) ) continue;
			firingPosition = Position + offset;
			flankUntil = Time.Now + (heavy ? 10 : 6);
			return;
		}
		firingPosition = Position;
		flankUntil = Time.Now + 1;
	}

	Vector3 Lead( Vector3 delta )
	{
		float speed = heavy ? 12000 : 1500;
		float time = delta.Length / speed;
		if ( !Large ) return velocity * Math.Min( time, .35f );
		// Refine travel time for approaching and receding vehicles.
		for ( int i = 0; i < 3; i++ )
			time = (delta + velocity * Math.Min( time, .85f )).Length / speed;
		var lead = velocity * Math.Min( time, .85f );
		var axis = (delta + lead).Normal;
		return axis.Dot( delta.Normal ) >= .90f && axis.Dot( Heading ) > (heavy ? .5f : 0) ? lead : default;
	}

	internal bool Aim( Vector3 origin, Vector3 muzzle, Vector3 forward, out Vector3 direction )
	{
		direction = forward;
		if ( !Eligible( Enemy ) ) return false;
		var delta = aimPoint - muzzle;
		if ( delta.Length < 1 ) return false;
		if ( !ClearShot( origin, Enemy, muzzle ) || !ClearShot( muzzle, Enemy, aimPoint ) )
		{
			FindLane( muzzle );
			return false;
		}
		if ( heavy || Large )
		{
			var lead = Lead( delta );
			if ( lead.Length > 1 && ClearShot( muzzle, Enemy, aimPoint + lead ) ) delta += lead;
		}
		if ( delta.Normal.Dot( forward ) < (heavy ? .96f : .98f) ) return false;
		direction = delta.Normal;
		return true;
	}
}

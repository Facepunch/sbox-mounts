using Sandbox;
using System;
using Move = ShadowsOfTheEmpire.LevelData.Move;

namespace ShadowsOfTheEmpire;

public sealed partial class EchoEncounter
{
	// Menu troops can all meet the same obstruction on the same tick.
	// No queue of actor references survives removal or a scene change.
	float nextInfantryPath, nextTraffic;
	internal void CheckWalkerTraffic()
	{
		if ( Time.Now < nextTraffic ) return;
		nextTraffic = Time.Now + .2f;
		foreach ( var scout in Scene.GetAllComponents<EchoWalker>() )
			if ( scout.Standalone && scout.Orders is { Moving: true } && GroundContact.Participant( scout ) )
				WarnInfantry( scout.WorldPosition, scout.Orders.TravelDirection, 60, 36, 230 );
		foreach ( var heavy in Scene.GetAllComponents<HothWalker>() )
			if ( heavy.Standalone && heavy.Orders is { Moving: true } && GroundContact.Participant( heavy ) )
				WarnInfantry( heavy.WorldPosition, heavy.Orders.TravelDirection, 120, 408, 3 * HothWalker.Travel * PcMeshes.Scale );
	}

	// Cover both EShd legs and the gap between them. No change to walker simulation.
	void WarnInfantry( Vector3 origin, Vector3 forward, float halfWidth, float halfLength, float lookAhead )
	{
		var lateral = Vector3.Cross( Vector3.Up, forward );
		foreach ( var actor in Actors )
		{
			if ( !actor.IsValid() || !actor.Standalone || actor.Beast || actor.DroidKind is 3 or 4 ||
				actor.Faction != "imperial" || !actor.Active || actor.Health <= 0 ) continue;
			var delta = actor.WorldPosition - origin;
			if ( Math.Abs( delta.z ) > 72 ) continue;
			float along = delta.Dot( forward );
			float offset = delta.Dot( lateral );
			if ( along < -halfLength - 12 || along > halfLength + lookAhead ||
				Math.Abs( offset ) >= halfWidth + 32 ) continue;
			actor.MakeRoom( offset < 0 ? -lateral : lateral, along - halfLength );
		}
	}

	internal bool ReserveInfantryPath()
	{
		if ( Time.Now < nextInfantryPath ) return false;
		nextInfantryPath = Time.Now + .05f;
		return true;
	}
}

public sealed partial class EchoCombat
{
	bool FootSoldier => Standalone && !Beast && !Droid;
	InfantryRoute route;
	EchoCombat rally;
	float checkRally, sightUntil;
	Vector3 sightPoint;
	Component sighted;

	Vector3 clearSide;
	float yieldUntil, urgency;
	internal void MakeRoom( Vector3 direction, float clearance )
	{
		if ( yieldUntil > Time.Now + .1f && clearance >= urgency ) return;
		clearSide = direction;
		urgency = clearance;
		yieldUntil = Time.Now + .26f;
	}

	bool YieldToWalker( float dt )
	{
		if ( Time.Now >= yieldUntil || Faction != "imperial" || Tags.Has( "xizor" ) ) return false;
		if ( !SupportedStep( clearSide, dt ) ) { yieldUntil = 0; return false; }
		if ( mode is Mode.Attack or Mode.Aim ) Enter( Mode.Chase );
		if ( mode == Mode.Idle ) Clip( Move.Walk );
		EchoPursuit.Turn( this, Facing, clearSide, true, dt );
		return true;
	}

	void ClearNavigation()
	{
		route = null;
		rally = null;
		sighted = null;
		checkRally = sightUntil = yieldUntil = 0;
	}

	bool HasContact()
	{
		var snapshot = report;
		return ImperialTargets.Hostile( target, this ) || snapshot.Current( this );
	}

	// Only follow another team's position, never borrow its target or extend
	// the lifetime of a report. A separated follower returns to its own lead.
	bool RallyPoint( out Vector3 point )
	{
		point = default;
		if ( leader.IsValid() )
		{
			rally = null;
			point = leader.WorldPosition;
			if ( (point - WorldPosition).WithZ( 0 ).LengthSquared > 120*120 ) return true;
			// An adjacent follower should not pin its own leader against a wall.
			if ( !GroundContact.Allies( this, leader.rally ) || !leader.rally.HasContact() ) return false;
			point = leader.rally.WorldPosition;
			return (point - WorldPosition).WithZ( 0 ).LengthSquared > 160*160;
		}
		if ( Time.Now >= checkRally )
		{
			checkRally = Time.Now + 1;
			rally = null;
			float best = 2400*2400;
			foreach ( var ally in Encounter.Actors )
			{
				if ( !ally.IsValid() || ally == this || !ally.FootSoldier ||
					!ally.target.IsValid() && !ally.report.Enemy.IsValid() ) continue;
				var distance = (ally.WorldPosition - WorldPosition).LengthSquared;
				if ( distance >= best || !GroundContact.Allies( this, ally ) ||
					!ally.HasContact() ) continue;
				rally = ally;
				best = distance;
			}
		}
		if ( !GroundContact.Allies( this, rally ) ||
			!rally.HasContact() )
		{
			rally = null;
			return false;
		}
		point = rally.WorldPosition;
		return (point - WorldPosition).WithZ( 0 ).LengthSquared is > 160*160 and <= 2400*2400;
	}

	void IdleMarch( float dt )
	{
		Vector3 point;
		if ( sighted.IsValid() && (sightPoint - WorldPosition).WithZ( 0 ).LengthSquared > 64*64 )
			point = sightPoint;
		else if ( !RallyPoint( out point ) )
		{
			route?.Stop();
			Clip( Move.Idle );
			return;
		}
		Clip( March( point, dt ) ? Move.Walk : Move.Idle );
	}

	bool March( Vector3 goal, float dt )
	{
		route ??= new InfantryRoute();
		return route.Step( this, goal, dt );
	}

	// Mutable route belongs to just one moving soldier. Retain a short prefix
	// of a mesh route only when blocked. Every move is still a swept PC stride.
	sealed class InfantryRoute
	{
		const int Limit = 12;
		Vector3[] corners;
		int index, count, neighbor;
		Vector3 destination, sample, avoidance, bypass;
		float nextPlan, nextCheck, nextSpacing, retry, bypassUntil, lastStep;
		int failures, hand;
		bool needsPath;

		internal void Stop()
		{
			index = count = failures = 0;
			nextCheck = nextSpacing = retry = bypassUntil = 0;
			needsPath = false;
			avoidance = default;
		}

		void Plan( EchoCombat actor, Vector3 goal )
		{
			var mesh = actor.Scene.NavMesh;
			if ( !mesh.IsEnabled || mesh.IsGenerating )
			{
				nextPlan = Time.Now + 1.5f;
				return;
			}
			if ( !actor.Encounter.ReserveInfantryPath() ) return;
			nextPlan = Time.Now + 1.5f;
			needsPath = false;
			index = count = 0;
			var path = mesh.CalculatePath( new() { Start = actor.WorldPosition, Target = goal } );
			if ( !path.IsValid || path.Points.Count < 2 ) return;
			corners ??= new Vector3[Limit];
			destination = goal;
			for ( int i = 0; i < path.Points.Count && count < Limit; ++i )
				corners[count++] = path.Points[i].Position;
			bypassUntil = 0;
		}

		void Spacing( EchoCombat actor )
		{
			nextSpacing = Time.Now + .2f;
			avoidance = default;
			var pos = actor.WorldPosition;
			var actors = actor.Encounter.Actors;
			int visits = Math.Min( 48, actors.Count );
			for ( int i = 0; i < visits; ++i )
			{
				if ( neighbor >= actors.Count ) neighbor = 0;
				var other = actors[neighbor++];
				if ( other == actor || !other.IsValid() || !other.Standalone || other.Beast ||
					!other.Active || other.Health <= 0 || other.Faction != actor.Faction ) continue;
				var offset = pos - other.WorldPosition;
				if ( Math.Abs( offset.z ) > 54 || offset.LengthSquared >= 52*52 ) continue;
				offset.z = 0;
				if ( offset.LengthSquared > .01f ) avoidance += offset.Normal * (1 - offset.Length / 52);
			}
		}

		internal bool Step( EchoCombat actor, Vector3 goal, float dt )
		{
			var pos = actor.WorldPosition;
			float now = Time.Now;
			if ( now - lastStep > .4f || (count > 0 && (destination - goal).LengthSquared > 240*240) ) Stop();
			lastStep = now;
			if ( now < retry ) return false;
			if ( hand == 0 ) hand = actor.Side < 0 ? -1 : 1;

			if ( now >= nextCheck )
			{
				if ( nextCheck > 0 && (pos - sample).WithZ( 0 ).LengthSquared < 8*8 )
				{
					needsPath = true;
					hand = -hand;
					bypassUntil = 0;
					if ( ++failures >= 3 )
					{
						retry = now + Math.Min( 1.4f, .15f * failures );
						nextCheck = retry + .65f;
						sample = pos;
						return false;
					}
				}
				else failures = 0;
				nextCheck = now + .65f;
				sample = pos;
			}
			if ( needsPath && now >= nextPlan ) Plan( actor, goal );
			while ( index < count && (corners[index] - pos).WithZ( 0 ).LengthSquared < 6*6 ) index++;
			if ( index == count && count > 0 )
			{
				needsPath = count == Limit;
				index = count = 0;
			}
			var delta = ((index < count ? corners[index] : goal) - pos).WithZ( 0 );
			if ( delta.LengthSquared < 1 ) return false;
			var direction = delta.Normal;
			if ( now >= nextSpacing ) Spacing( actor );
			if ( now < bypassUntil ) direction = bypass;
			else if ( count == 0 && actor.leader.IsValid() && actor.leader.target == actor.target && delta.Length > 140 )
			{
				var across = Vector3.Cross( Vector3.Up, direction );
				float lateral = (actor.leader.WorldPosition - pos).Dot( across ) + (actor.Side == 2 ? 104 : actor.Side * 52);
				direction = (direction + across * Math.Clamp( lateral / 100, -.6f, .6f )).Normal;
			}
			if ( now >= bypassUntil && avoidance.LengthSquared > .001f )
			{
				var lateral = avoidance - direction * avoidance.Dot( direction );
				direction = (direction + lateral * 1.6f).Normal;
			}
			float dot = EchoPursuit.Turn( actor, actor.Facing, direction, true, dt );
			if ( dot < .35f ) return false;
			if ( actor.SupportedStep( direction, dt ) ) return true;

			// A door, teammate or unmeshed prop can block a valid corridor.
			// Try one tangent each way and commit briefly instead of oscillating.
			var block = actor.Scene.Trace.Box( actor.MovementBounds, pos, pos + direction * 8 )
				.IgnoreGameObjectHierarchy( actor.GameObject ).Run();
			var normal = block.Normal.WithZ( 0 );
			bool wall = block.Hit && normal.LengthSquared > .25f &&
				(!block.GameObject.IsValid() || !block.GameObject.Tags.Has( "npc" ));
			// Navmesh steps can exceed the infantry hull's climb. Follow the
			// physical wall toward the goal instead of revisiting a bad corner.
			var side = Vector3.Cross( Vector3.Up, wall ? normal.Normal : delta.Normal ) * hand;
			if ( wall && side.Dot( goal - pos ) < 0 ) side = -side;
			if ( count == 0 ) needsPath = true;
			for ( int i = 0; i < 2; ++i, side = -side )
			{
				var end = pos + side * 22;
				var hit = actor.Scene.Trace.Box( actor.MovementBounds, pos, end )
					.IgnoreGameObjectHierarchy( actor.GameObject ).Run();
				if ( hit.StartedSolid || hit.Hit || !actor.SupportedStep( side, dt ) ) continue;
				bypass = side;
				bypassUntil = now + .55f;
				if ( wall && count > 0 )
				{
					index = count = 0;
					bypassUntil = now + 1.4f;
					nextPlan = Math.Max( nextPlan, bypassUntil );
				}
				if ( i == 1 ) hand = -hand;
				return true;
			}
			retry = now + .16f;
			return false;
		}
	}
}

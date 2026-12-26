using Sandbox;
using System;
using Move = ShadowsOfTheEmpire.LevelData.Move;

namespace ShadowsOfTheEmpire;

public sealed partial class EchoCombat
{
	// Host only. A leader owns three reservations. No scene registry or
	// replicated references to local map objects.
	EchoCombat leader, left, right, rear;
	GroundContact report;
	float regroupAt, transmitAt, sidestepUntil, nextLane;
	Vector3 sidestep;
	bool HasTeam => left != null || right != null || rear != null;
	int Side => leader == null ? 0 : leader.left == this ? -1 : leader.right == this ? 1 : 2;

	void LeaveTeam()
	{
		if ( leader != null )
		{
			if ( leader.left == this ) leader.left = null;
			if ( leader.right == this ) leader.right = null;
			if ( leader.rear == this ) leader.rear = null;
			leader = null;
		}
		left?.LeaveTeam();
		right?.LeaveTeam();
		rear?.LeaveTeam();
		left = right = rear = null;
	}

	protected override void OnDisabled()
	{
		ResetTeam();
		base.OnDisabled();
	}

	void ResetTeam()
	{
		LeaveTeam();
		ClearNavigation();
		report = default;
		regroupAt = transmitAt = nextLane = sidestepUntil = 0;
	}

	bool Together( EchoCombat other ) => GroundContact.Allies( this, other ) &&
		Encounter == other.Encounter && (WorldPosition - other.WorldPosition).LengthSquared <= 960*960;

	void Group()
	{
		if ( leader != null && !Together( leader ) ) LeaveTeam();
		if ( leader != null || Time.Now < regroupAt ) return;
		regroupAt = Time.Now + 1;
		if ( left != null && !Together( left ) ) left.LeaveTeam();
		if ( right != null && !Together( right ) ) right.LeaveTeam();
		if ( rear != null && !Together( rear ) ) rear.LeaveTeam();
		if ( left != null && right != null && rear != null ) return;
		foreach ( var other in Encounter.Actors )
		{
			if ( !Together( other ) || other.leader != null || other.HasTeam ||
				(other.WorldPosition - WorldPosition).LengthSquared > 480*480 ) continue;
			other.leader = this;
			if ( left == null ) left = other;
			else if ( right == null ) right = other;
			else rear = other;
			if ( left != null && right != null && rear != null ) break;
		}
	}

	internal void Receive( GroundContact contact )
	{
		// Prefer a fireteam's established contact over unrelated broadcasts.
		if ( report.Enemy != contact.Enemy && report.Current( this ) &&
			(leader == null || leader.target != contact.Enemy) ) return;
		report = contact;
	}

	void Coordinate()
	{
		if ( !GroundContact.Participant( this ) ) { ResetTeam(); return; }
		Group();
		if ( sighted != null && (Time.Now >= sightUntil || !ImperialTargets.Hostile( sighted, this )) )
			sighted = null;
		if ( Time.Now < transmitAt || !target.IsValid() ) return;
		transmitAt = Time.Now + .75f;
		if ( ImperialTargets.Hostile( target, this ) && Clear( target ) )
		{
			var point = AimPoint( target );
			if ( FootSoldier )
			{
				sighted = target;
				sightPoint = point;
				sightUntil = Time.Now + 4;
			}
			GroundContact.Send( this, target, point );
		}
	}

	// A runner uses the stored point until its own eye trace confirms the
	// reported actor. Never update a hidden contact from its live transform.
	bool Investigate( float dt )
	{
		if ( timer <= 0 )
		{
			// Preserve ordinary close sight priority without the noise path's
			// hidden fallback. Only confirm a distant report by direct sight.
			target = EchoPursuit.Select( this, Eye, Facing, SightSquared, true );
			if ( !target.IsValid() && Clear( report.Enemy ) ) target = report.Enemy;
		}
		if ( target.IsValid() )
		{
			report = default;
			Enter( Mode.Chase );
			return true;
		}
		var flat = (report.Point - WorldPosition).WithZ( 0 );
		if ( timer <= 0 )
		{
			timer = .25f;
			if ( Time.Now >= nextLane && AllyInLane( Eye, report.Point, report.Enemy ) )
				FindLane( report.Enemy, report.Point );
		}
		if ( flat.Length < 64 ) { report = default; return false; }
		bool moved;
		if ( FootSoldier && Time.Now >= sidestepUntil ) moved = March( report.Point, dt );
		else
		{
			float dot = EchoPursuit.Turn( this, Facing, flat, true, dt );
			moved = Time.Now < sidestepUntil ? SupportedStep( sidestep, dt ) : dot > .5f && TeamStep( flat, dt );
		}
		Clip( moved ? Move.Walk : Move.Idle );
		return true;
	}

	bool SupportedStep( Vector3 direction, float dt )
	{
		var end = WorldPosition + direction * (5 * PcMeshes.Scale * dt);
		var floor = Scene.Trace.Ray( end + Vector3.Up * 10, end - Vector3.Up * 18 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		return floor.Hit && !floor.StartedSolid && floor.Normal.z > .6f && Advance( direction, dt );
	}

	bool TeamStep( Vector3 flat, float dt )
	{
		var forward = flat.Normal;
		var across = Vector3.Cross( Vector3.Up, forward );
		if ( leader != null )
		{
			// Project a moving column into separate lanes. Rear trails the lead.
			var offset = leader.WorldPosition - WorldPosition;
			float lateral = offset.Dot( across ) + (Side == 2 ? 104 : Side * 52);
			float ahead = offset.Dot( forward ) + (Side == 2 ? -42 : 20);
			if ( ahead < -60 && Math.Abs( lateral ) < 24 ) return false;
			var step = forward * Math.Clamp( ahead + 60, 0, 110 ) + across * Math.Clamp( lateral, -90, 90 );
			if ( step.Length > 1 && SupportedStep( step.Normal, dt ) ) return true;
		}
		return SupportedStep( forward, dt );
	}

	bool AllyInLane( Vector3 start, Vector3 end, Component intended )
	{
		var hit = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( !hit.Hit || !hit.GameObject.IsValid() || ImperialTargets.BelongsTo( hit.GameObject, intended ) ) return false;
		var obj = hit.GameObject;
		if ( obj.GetComponentInParent<EchoWalker>().IsValid() || obj.GetComponentInParent<HothWalker>().IsValid() )
			return Faction == "imperial";
		return obj.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { Health: > 0 } npc &&
			(npc.Faction == Faction || Faction == "imperial" && npc.Faction == "sote_imperial");
	}

	void FindLane( Component intended, Vector3 point )
	{
		var flat = (point - WorldPosition).WithZ( 0 );
		if ( Time.Now < sidestepUntil || flat.Length < 1 ) return;
		nextLane = Time.Now + .45f;
		var side = Vector3.Cross( Vector3.Up, flat.Normal ) * (Side < 0 ? -1 : 1);
		for ( int i = 0; i < 2; i++, side = -side )
		{
			var shift = side * 42;
			if ( !EchoPursuit.Clear( this, Eye + shift, intended, point ) ) continue;
			var trace = Scene.Trace.Box( MovementBounds,
				WorldPosition, WorldPosition + shift ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( trace.Hit || trace.StartedSolid ) continue;
			sidestep = side;
			sidestepUntil = Time.Now + .7f;
			if ( mode is Mode.Aim or Mode.Attack ) Enter( Mode.Chase );
			return;
		}
	}

	bool MoveToLane( float dt )
	{
		if ( Time.Now >= sidestepUntil ) return false;
		if ( !ImperialTargets.Hostile( target, this ) || !SupportedStep( sidestep, dt ) )
		{
			sidestepUntil = 0;
			return false;
		}
		EchoPursuit.Turn( this, Facing, (target.WorldPosition - WorldPosition).WithZ( 0 ), true, dt );
		return true;
	}
}

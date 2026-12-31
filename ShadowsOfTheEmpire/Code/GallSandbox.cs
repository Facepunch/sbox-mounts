using Sandbox;
using Sandbox.Npcs;
using System;

namespace ShadowsOfTheEmpire;

// Host decisions for menu spawns only. Positions here are world units except
// inside MenuHop, where the PC flight solver takes DATA15 coordinates.
public sealed partial class GallBoss : ISupportRadio
{
	SupportRadio radio;
	float ISupportRadio.RadioRange => Standalone && (!Ship || State == 0) ? (Ship ? 8000 : 1800) : 0;
	void ISupportRadio.ReceiveReport( GroundContact report )
	{
		if ( MenuEnemy( report.Enemy ) ) radio.Receive( this, report );
	}

	Vector3 menuHome, lastSeen, patrolPoint, friendly, diversionPoint, lastLanding;
	float memory, patrolTime, diversion, retryHop;
	bool supporting;
	int side = 1;

	bool MenuEnemy( Component actor ) => ImperialTargets.Hostile( actor, this ) &&
		!(actor is BaseNpc npc && npc.Faction == Factions.Citizen);

	void Remember( Component actor )
	{
		lastSeen = ImperialTargets.Center( actor );
		memory = 6;
	}

	bool MenuClear( Vector3 a, Vector3 b, Component victim )
	{
		var trace = Scene.Trace.Ray( a, b ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return !trace.StartedSolid && (!trace.Hit || (victim.IsValid() && ImperialTargets.BelongsTo( trace.GameObject, victim )));
	}

	bool MenuMuzzle( Vector3 point ) => target.IsValid() &&
		MenuClear( WorldPosition + Vector3.Up * EyeHeight, point, target ) && MenuClear( point, AimPoint, target );

	bool ignoredLastStep;
	void SenseMenu()
	{
		bool informed = radio.Contact.Current( this );
		if ( !informed ) supporting = false;
		bool ignore = ImperialTargets.IgnorePlayers;
		if ( ignore && !ignoredLastStep ) memory = scan = 0;
		ignoredLastStep = ignore;
		memory -= Step;
		patrolTime -= Step;
		retryHop -= Step;
		diversion -= Step;
		if ( target != null && !MenuEnemy( target ) )
		{
			target = null;
			scan = memory = 0;
		}
		if ( (scan -= Step) > 0 ) return;
		scan = .2f;
		var eye = WorldPosition + Vector3.Up * EyeHeight;
		Component chosen = null;
		float best = float.MaxValue;
		foreach ( var receiver in Scene.GetAllComponents<IDamageable>() )
		{
			if ( receiver is not Component actor || !MenuEnemy( actor ) ) continue;
			var point = ImperialTargets.Center( actor );
			float cost = (point - eye).LengthSquared * (actor == target ? .64f : 1);
			if ( informed && actor == radio.Contact.Enemy ) cost *= .5f;
			if ( cost < 1 || cost >= best || !MenuClear( eye, point, actor ) ) continue;
			chosen = actor;
			best = cost;
		}
		if ( target != chosen )
		{
			diversion = 0;
			if ( !Ship && State is 0 or 5 or 12 ) { FettWait(); FettPlay( 0 ); }
		}
		target = chosen;
		if ( target.IsValid() )
		{
			Remember( target );
			radio.Broadcast( this, target );
		}
		supporting = informed && (!target.IsValid() || target == radio.Contact.Enemy);
		if ( supporting ) friendly = radio.Contact.Sender.WorldPosition;
	}

	Vector3 Destination()
	{
		if ( target.IsValid() ) return AimPoint;
		if ( supporting ) return radio.Contact.Point;
		if ( memory > 0 && (lastSeen - WorldPosition).WithZ( 0 ).Length > 120 ) return lastSeen;
		if ( patrolTime <= 0 || (patrolPoint - WorldPosition).WithZ( 0 ).Length < 120 )
		{
			var radius = Ship ? 1500 : 780;
			patrolPoint = menuHome + Rotation.FromYaw( Game.Random.Float( -180, 180 ) ) * Vector3.Left * radius;
			patrolTime = Ship ? 14 : 8;
		}
		return patrolPoint;
	}

	bool Landing( Vector3 point, out Vector3 result )
	{
		var zone = source.Zones[0];
		var floor = Scene.Trace.Ray( (point + Vector3.Up * 45) * Unit, (point - Vector3.Up * 80) * Unit )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).Run();
		result = floor.EndPosition / Unit + Vector3.Up * .08f;
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .78f ) return false;
		for ( int i = 0; i < 4; i++ )
		{
			var foot = result + Rotation.FromYaw( 90 * i ) * Vector3.Left * (zone.Radius * .8f);
			var support = Scene.Trace.Ray( (foot + Vector3.Up) * Unit, (foot - Vector3.Up) * Unit )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).Run();
			if ( !support.Hit || support.StartedSolid || support.Normal.z < .78f ) return false;
		}
		return FettSweep( result, result );
	}

	void RecoverFlight()
	{
		FettWait();
		FettPlay( 4 );
		fettHeight = 3;
		retryHop = .25f;
		fettTicks = 15;
	}

	void MenuHop()
	{
		if ( retryHop > 0 ) { FettWait(); return; }
		retryHop = .6f;
		var here = FettPosition;
		var goal = Destination() / Unit;
		var delta = (goal - here).WithZ( 0 );
		var axis = delta.Length > 1 ? delta.Normal : WorldRotation.Left.WithZ( 0 ).Normal;
		float best = float.NegativeInfinity;
		Vector3 landing = default;
		// Keep the best fully swept parabola, including its original random
		// apex. Planning the winner twice would roll a different trajectory.
		float apex = 0, duration = 0;
		for ( int i = 0; i < 12; i++ )
		{
			float angle = (i % 2 == 0 ? side : -side) * (i / 2 * 26 + 8);
			bool close = target.IsValid() && delta.Length < 110;
			var candidate = close
				? goal - Rotation.FromYaw( angle ) * axis * (i % 3 == 0 ? 56 : 32)
				: here + Rotation.FromYaw( angle ) * axis * Math.Clamp( delta.Length, 24, i % 3 == 0 ? 72 : 44 );
			if ( !Landing( candidate, out var at ) ) continue;
			float travel = (here - at).Length;
			if ( travel < 14 || travel > 110 ) continue;
			float distance = (at - goal).Length;
			float score = close ? -Math.Abs( distance - 43 ) : -distance;
			if ( (lastLanding - at).Length < 16 ) score -= 22;
			if ( supporting )
			{
				var ally = friendly / Unit;
				if ( (ally - at).Length < 12 ) continue;
				score -= 18 * (ally - goal).Normal.Dot( (at - goal).Normal );
			}
			if ( target.IsValid() || supporting || memory > 0 )
			{
				var eye = (at + Vector3.Up * 5) * Unit;
				if ( MenuClear( eye, goal * Unit, target ) ) score += 40;
				score += Math.Clamp( at.z - here.z, -10, 20 );
				if ( Health < 500 && !MenuClear( eye - Vector3.Up * 42, goal * Unit, target ) ) score += 12;
			}
			if ( score <= best || !FettPlan( at, 9 ) ) continue;
			best = score;
			landing = at;
			apex = fettApex;
			duration = fettDuration;
		}
		if ( duration == 0 )
		{
			if ( fettHeight > .5f && Landing( here, out var below ) && below.z <= here.z && FettSweep( here, below ) )
			{
				fettFrom = here;
				fettTo = below;
				fettApex = here.z;
				fettElapsed = 0;
				fettDuration = Math.Max( .3f, (here.z - below.z) / 20 );
				State = 13;
				FettPlay( 3 );
				return;
			}
			FettWait();
			return;
		}
		lastLanding = here;
		side = -side;
		fettTo = landing;
		fettApex = apex;
		fettDuration = duration;
		fettPerch = landing.z > goal.z + 5;
		fettTicks = FettCount( 60, 60 );
		FettPlay( apex - here.z > 20 && FettClip != 4 ? 1 : 4 );
	}
}

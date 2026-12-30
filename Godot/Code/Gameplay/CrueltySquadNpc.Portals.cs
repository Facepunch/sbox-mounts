using System;

namespace CrueltySquad;

/// <summary>
/// Through the Portal mount's portals. They carry players and loose things by themselves, but not what walks on a
/// CharacterController. Someone going into one leaves the controller and goes on as they were, through the wall and only
/// within the opening; once their middle is behind it they're moved to the other one, and walk on out of that until
/// they're clear of the wall it's in. Bodies go the same way, and enemies count portals when they work out how to get somewhere.
/// </summary>
public sealed partial class CrueltySquadNpc
{
	CrueltySquadPortals.End _portal;   // the one it's in, going in or coming out
	bool _leaving;
	List<Vector3> _beyond;             // the rest of the way, from the other side

	// A body lies flat on its origin.
	float HalfTall => IsDead || !Controller.IsValid() ? 5 : Controller.Height * 0.5f;
	float HalfWide => IsDead || !Controller.IsValid() ? 5 : Controller.Radius;

	/// <summary>Whether it's in a portal, or about to go into one.</summary>
	bool AtPortal( float dt )
	{
		if ( _portal is not null )
			return true;

		var portals = CrueltySquadPortals.Open( Scene );
		if ( portals.Count == 0 )
			return false;

		var tall = HalfTall;
		var wide = HalfWide;
		if ( tall > CrueltySquadPortals.HalfHeight || wide > CrueltySquadPortals.HalfWidth )
			return false; // too big to fit

		var middle = WorldPosition + Vector3.Up * tall;
		foreach ( var portal in portals )
		{
			var at = portal.At.PointToLocal( middle );
			if ( at.x < 0 || MathF.Abs( at.y ) > CrueltySquadPortals.HalfWidth || MathF.Abs( at.z ) > CrueltySquadPortals.HalfHeight )
				continue;

			// How far its middle is from the wall when it touches it, and a step more.
			var approach = -_velocity.Dot( portal.Normal );
			var reach = (portal.Level ? tall : wide) + 6 + MathF.Max( approach, 0 ) * dt;
			if ( at.x > reach )
				continue;

			// It has to be going in, or standing on it and not on its way up out of it; and no more than a step below the
			// bottom of it.
			if ( approach <= (portal.Floor ? -1 : 1) )
				continue;
			if ( !portal.Level && at.z - tall < -CrueltySquadPortals.HalfHeight - 0.35f * Inch )
				continue;

			_portal = portal;
			_leaving = false;
			return true;
		}
		return false;
	}

	void MoveThroughPortal( float dt )
	{
		var tall = HalfTall;
		var wide = HalfWide;
		var way = _leaving ? _portal.Normal : -_portal.Normal;

		// It doesn't stop in the middle, whatever it's thinking of. Nothing holds it down in there but a floor's own pull.
		var velocity = _velocity;
		if ( !_portal.Level )
			velocity.z = 0;
		else if ( !_leaving && _portal.Floor )
			velocity.z -= Gravity * Inch * dt;
		var least = (_portal.Floor && _leaving ? 7.6f : 1.5f) * Inch;
		var along = velocity.Dot( way );
		if ( along < least )
			velocity += way * (least - along);

		var middle = Inside( WorldPosition + Vector3.Up * tall + velocity * dt, tall, wide );
		_velocity = velocity;

		if ( !_leaving && _portal.At.PointToLocal( middle ).x < 0 )
		{
			middle = _portal.Through( middle );
			_velocity = _portal.ThroughDirection( velocity );
			var turned = _portal.ThroughDirection( Rotation.FromYaw( _lookYaw ).Forward ).WithZ( 0 );
			_portal = _portal.Reverse;
			_leaving = true;

			// Out of a floor it would only drop back in: over the edge with it.
			if ( _portal.Floor )
				_velocity += _portal.At.Rotation.Up * 3.5f * Inch;

			if ( turned.Length < 0.1f )
				turned = _portal.Level ? _portal.At.Rotation.Up.WithZ( 0 ) : _portal.Normal.WithZ( 0 );
			_lookYaw = _idleYaw = Rotation.LookAt( turned ).Yaw();
			WorldPosition = middle - Vector3.Up * tall;
			WorldRotation = Rotation.FromYaw( _lookYaw );
			Transform.ClearInterpolation();
			CameOut();
			return;
		}

		WorldPosition = middle - Vector3.Up * tall;
		if ( !_leaving || _portal.At.PointToLocal( middle ).x < (_portal.Level ? tall : wide) + 1 )
			return;

		// Clear of it, and on its own feet again.
		_portal = null;
		if ( Controller.IsValid() && Controller.Enabled )
			Controller.Punch( Vector3.Zero );
	}

	/// <summary>Keeps it within the opening, and in a wall's off the bottom edge.</summary>
	Vector3 Inside( Vector3 middle, float tall, float wide )
	{
		var at = _portal.At.PointToLocal( middle );
		var across = CrueltySquadPortals.HalfWidth - wide;
		var up = CrueltySquadPortals.HalfHeight - (_portal.Level ? wide : tall);
		return _portal.At.PointToWorld( new Vector3( at.x, Math.Clamp( at.y, -across, across ), Math.Clamp( at.z, -up, up ) ) );
	}

	/// <summary>Somewhere else all at once: what it remembers of where it was goes with it.</summary>
	void CameOut()
	{
		_path = _beyond ?? [];
		_beyond = null;
		if ( Controller.IsValid() && Controller.Enabled )
			Controller.Punch( Vector3.Zero ); // off the ground: no steering till it's clear
		_stuckFrom = WorldPosition;
		_stuckCheck = 1;
		_groundZ = WorldPosition.z;
		_distance = DistanceToTarget;
		if ( _patrolA is { } a && _patrolB is { } b )
		{
			_patrolA = WorldPosition;
			_patrolB = WorldPosition + (b - a);
		}
	}

	/// <summary>The way there on foot, how long it is, and how far short of it that ends.</summary>
	static List<Vector3> Walk( Sandbox.Navigation.NavMesh nav, Vector3 from, Vector3 to, out float length, out float shortBy )
	{
		length = 0;
		shortBy = float.MaxValue;
		var path = nav.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = from, Target = nav.GetClosestPoint( to ) ?? to } );
		if ( !path.IsValid || path.Points.Count == 0 )
			return null;

		var points = path.Points.Select( p => p.Position ).ToList();
		for ( var i = 1; i < points.Count; i++ )
			length += points[i].Distance( points[i - 1] );
		shortBy = points[^1].Distance( to );
		if ( points.Count > 1 )
			points.RemoveAt( 0 );
		return points;
	}

	/// <summary>Takes the way through a portal if that's shorter than going round, or the only one. False to go on foot.</summary>
	bool PathThroughPortal( Sandbox.Navigation.NavMesh nav, Vector3 goal )
	{
		var portals = CrueltySquadPortals.Open( Scene );
		if ( portals.Count == 0 || HalfTall > CrueltySquadPortals.HalfHeight || HalfWide > CrueltySquadPortals.HalfWidth )
			return false;

		// Ending up a floor below what it's after isn't getting there.
		const float Near = 1.5f * Inch;
		var walk = Walk( nav, WorldPosition, goal, out var best, out var missed );
		if ( walk is null || missed > Near )
			best = float.MaxValue;

		List<Vector3> there = null, beyond = null;
		foreach ( var portal in portals )
		{
			var other = portal.Reverse;
			if ( WorldPosition.Distance( portal.At.Position ) + goal.Distance( other.At.Position ) - 2 * CrueltySquadPortals.HalfHeight >= best )
				continue;

			// One it can walk into or onto, and out of the other without a fall that would hurt.
			if ( portal.Level && !portal.Floor )
				continue;
			if ( FloorBelow( portal.At.Position + portal.Normal * (HalfWide + 4), CrueltySquadPortals.HalfHeight + 0.35f * Inch ) is not { } before
				|| FloorBelow( other.At.Position + other.Normal * (HalfWide + 8), 7 * Inch ) is not { } after )
				continue;

			var to = Walk( nav, WorldPosition, before, out var first, out var missedPortal );
			if ( to is null || missedPortal > Near || first >= best )
				continue;
			var on = Walk( nav, after, goal, out var second, out var missedGoal );
			if ( on is null || missedGoal > Near || first + second >= best )
				continue;

			best = first + second;
			// To it, and on past it.
			var last = to.Count > 1 ? to[^2] : WorldPosition;
			var ahead = portal.Floor ? (portal.At.Position - last).WithZ( 0 ).Normal * 2.5f : -portal.Normal * 4;
			to[^1] = before;
			to.Add( before + ahead * Inch );
			there = to;
			beyond = on;
		}

		if ( there is null )
			return false;
		// Right in front of it already: straight in.
		if ( there.Count > 1 && there[^2].Distance( WorldPosition ) < 0.6f * Inch )
			there.RemoveRange( 0, there.Count - 1 );
		_path = there;
		_beyond = beyond;
		return true;
	}

	Vector3? FloorBelow( Vector3 from, float down )
	{
		var tr = Scene.Trace.Ray( from, from + Vector3.Down * (down + 4) ).WithoutTags( "npc", "player", "debris", "trigger", "ragdoll", "water" ).Run();
		return tr.Hit && !tr.StartedSolid ? tr.EndPosition : null;
	}
}

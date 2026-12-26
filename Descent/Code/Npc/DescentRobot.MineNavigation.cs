using System;

namespace Descent;

public sealed partial class DescentRobot
{
	// AIPATH.C create_path_points. Search scratch is local to a build.
	// Each moving robot retains at most MAX_PATH_LENGTH + 1 segment IDs.
	int[] _route;
	int _routeCount, _routeIndex, _routeGoal;
	bool _portal, _stationChasing;

	bool Passable( int segment, int side ) => _mine.CanFly( segment, side ) ||
		_mine.CanRobotOpen( segment, side, RobotIndex, _behavior );

	int SideTo( int segment, int next )
	{
		for ( int i = 0; i < 6; i++ )
			if ( _mine.Neighbor( segment, i ) == next ) return i;
		return -1;
	}

	void PlanRoute( int goal, int depth, int avoid )
	{
		int n = _mine.SegmentCount;
		Span<int> queue = stackalloc int[n];
		Span<int> parent = stackalloc int[n];
		Span<byte> steps = stackalloc byte[n];
		Span<int> order = stackalloc int[6];
		parent.Fill( -1 );
		for ( int i = 0; i < 6; i++ ) order[i] = i;
		for ( int i = 0; i < 6; i++ )
		{
			int other = (_mine.Random15() * 6) >> 15; // AIPATH.C create_random_xlate
			(order[other], order[i]) = (order[i], order[other]);
		}
		queue[0] = _segment;
		parent[_segment] = _segment;
		steps[_segment] = 0;
		int tail = 1, end = _segment;
		for ( int head = 0; head < tail; head++ )
		{
			int from = queue[head];
			if ( from == goal ) { end = from; break; }
			foreach ( int side in order )
			{
				int child = _mine.Neighbor( from, side );
				if ( (uint)child >= n || child == avoid || parent[child] != -1 || !Passable( from, side ) ) continue;
				queue[tail++] = child;
				parent[child] = from;
				end = child;
				steps[child] = (byte)(steps[from] + 1);
				if ( steps[child] == depth ) goto Complete;
			}
		}
		Complete:
		_route ??= new int[31];
		_routeGoal = goal;
		_routeCount = steps[end] + 1;
		_routeIndex = 0;
		_portal = false;
		for ( int i = _routeCount - 1; i >= 0; i-- )
		{
			_route[i] = end;
			end = parent[end];
		}
	}

	Vector3 FollowRoute( int goal, int depth, int avoid, float dt )
	{
		bool rebuild = _routeGoal != goal || _routeIndex >= _routeCount;
		for ( int i = _routeIndex; !rebuild && i < _routeCount; i++ )
			if ( _route[i] == avoid ) rebuild = true;
		if ( !rebuild && _routeIndex > 0 )
		{
			int from = _route[_routeIndex - 1], to = _route[_routeIndex];
			int side = SideTo( from, to );
			rebuild = (_segment != from && _segment != to) || side < 0 || !Passable( from, side );
		}
		if ( rebuild ) PlanRoute( goal, depth, avoid );
		if ( _routeCount < 2 ) return Vector3.Zero;
		float threshold = QuickMagnitude( Velocity ) * dt * 2 + 2 * MovementScale;
		while ( _routeIndex < _routeCount )
		{
			var point = _mine.SegmentCenter( _route[_routeIndex] );
			if ( _portal )
			{
				int from = _route[_routeIndex - 1];
				var center = _mine.SideCenter( from, SideTo( from, _route[_routeIndex] ) );
				point = center + (center - _mine.SegmentCenter( from )) / 16;
			}
			var delta = point - WorldPosition;
			if ( QuickMagnitude( delta ) >= threshold ) return delta.Normal;
			if ( _portal ) _portal = false;
			else { _routeIndex++; _portal = !_runFrom; }
		}
		return Vector3.Zero;
	}

	(Vector3, Move)? MineSteer( GameObject target, Vector3? point, float distance, float dt )
	{
		if ( !_mine.IsValid() || _mine.SegmentCount == 0 ) return null;
		UpdateMineSegment();
		if ( _segment < 0 ) return null;
		if ( _leavingGenerator )
		{
			// AI.C follows the creation path even without an enemy in the
			// generator segment. A normal robot can break off on acquisition.
			if ( _routeIndex < _routeCount && (_segment == _route[0] || (!_runFrom && Visibility_ < 2 && _awareness < 3)) )
			{
				var exit = FollowRoute( -2, 6, -1, dt );
				if ( exit.LengthSquared > 0 ) return (exit, Move.Path);
			}
			_leavingGenerator = false;
		}
		// AI.C AIM_STILL allows evasion and contact attacks, not pursuit by a sentry.
		if ( _behavior == Still && Info.AttackType != 1 ) return (Vector3.Zero, Move.Rest);
		if ( _behavior == Station && _awareness >= 3 && RobotIndex != 7 ) _stationChasing = true;
		bool station = _behavior == Station && !_stationChasing;
		int goal, depth, avoid = -1;
		if ( _runFrom )
		{
			if ( !target.IsValid() || (Visibility_ == 0 && _awareness == 0) ) return (Vector3.Zero, Move.Rest);
			goal = -2;
			if ( point.HasValue ) avoid = _mine.FindSegment( point.Value );
			if ( avoid == _segment ) avoid = -1;
			depth = _route == null ? 5 : 7;
		}
		else if ( _behavior == Station && Visibility_ == 0 && (!target.IsValid() || distance > 80 * MovementScale)
			&& Connection.All.Count <= 1 && (uint)_home < _mine.SegmentCount && _segment != _home )
		{
			_stationChasing = false;
			goal = _home;
			depth = 15;
		}
		else
		{
			if ( station && Info.AttackType != 1 ) return (Vector3.Zero, Move.Rest);
			if ( !target.IsValid() || Visibility_ > 0 || !point.HasValue )
			{
				_routeCount = 0;
				return null;
			}
			goal = _mine.FindSegment( point.Value );
			if ( goal < 0 || goal == _segment ) return null;
			depth = 8;
		}
		var direction = FollowRoute( goal, depth, avoid, dt );
		return direction.LengthSquared == 0 ? (Vector3.Zero, Move.Rest) : (direction, Move.Path);
	}

	static Vector3 QuickNormal( Vector3 v )
	{
		float magnitude = QuickMagnitude( v );
		return magnitude > 0 ? v / magnitude : Vector3.Zero;
	}

	// AIPATH.C ai_path_set_orient_and_vel owns motion along the route.
	// Do not feed a segment waypoint into the open-space strafing controller.
	void FollowMineVelocity( Vector3 direction, float dt )
	{
		var goal = QuickNormal( direction );
		float dot = goal.Dot( QuickNormal( Forward ) );
		var heading = dot < -15f / 16 ? goal : QuickNormal( Velocity ) + goal * 0.5f;
		if ( dot < 0 ) dot *= -0.25f;
		float speed = Profile.maxSpeed * MovementScale * (_runFrom ? 1.5f : 1);
		Velocity = QuickNormal( heading ) * (speed * dot * Damping( Math.Clamp( Profile.drag, 0, 1 ), dt ));
		FaceDirection( goal, _runFrom ? Info.TurnTime[4] * 0.5f : Profile.turnTime, dt );
	}

	// Only a changed fixed-point position can cross a segment plane.
	// Comparing mine-local coordinates also accounts for level transforms.
	RetailMine.Point? _lastMinePoint;
	void UpdateMineSegment()
	{
		if ( !_mine.IsValid() || _mine.SegmentCount == 0 ) return;
		var point = _mine.LocalPoint( WorldPosition );
		if ( _lastMinePoint == point ) return;
		_lastMinePoint = point;
		int next = _mine.Mine.FindSegment( point, _segment );
		if ( next == _segment ) return;
		_mine.RobotRelink( this, _segment, next );
		_segment = next;
	}

	void MineContact( GameObject hit )
	{
		if ( !_mine.IsValid() || !hit.IsValid() || hit.GetComponent<DescentWall>() is not { } wall || wall.Level != _mine ) return;
		int segment = wall.Segment, side = wall.Side;
		if ( _mine.Neighbor( segment, side ) == _segment )
		{
			side = _mine.ConnectedSide( segment, side );
			segment = _segment;
		}
		if ( side >= 0 && !_mine.CanFly( segment, side ) ) _mine.RobotContact( segment, side, RobotIndex, _behavior );
	}
}

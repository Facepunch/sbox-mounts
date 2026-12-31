using System;

namespace Descent;

public sealed partial class DescentRobot
{
	Vector3? _waypoint, _goal, _crowdPoint, _probePos;
	GameObject _chasing;
	bool _searching, _recovering, _pursuing;
	float _scanAt, _progressAt, _progress, _nextCrowd, _laneAt, _crowdUntil, _probeAt;
	float? _clearSince;
	int _side, _probe, _search, _stall = 1;
	DescentRobot _blocker;
	Vector3 _separation;

	// Shared four-leg budget from descent_navigation.lua. No actor references retained.
	SceneTraceResult? Leg( Vector3 a, Vector3 b )
	{
		var state = Shared;
		if ( state.ScanTime != Time.Now ) { state.ScanTime = Time.Now; state.Credits = 0; }
		if ( state.Credits >= 4 ) return null;
		state.Credits++;
		return MovementHull( a, b, Enemy );
	}

	// descent_navigation.lua Descent_GetRememberedGoal. Navigation also
	// asks for a goal when the current hostile is temporarily out of sight.
	Vector3? RememberedGoal( GameObject target, out bool heard )
	{
		heard = _heardTarget == target && Time.Now < _heardUntil && _heardAt >= _lastVisibleTime;
		return (heard ? _heardPosition : null) ?? (_lastSeenEnemy == target ? _lastSeenPosition : null)
			?? (_hitTarget == target ? _hitPosition : null);
	}

	bool Remember( GameObject target, out Vector3? point )
	{
		point = null;
		// descent_ai.lua permits investigation of a neutral contact. The
		// separate ValidTarget check still requires hostility to open fire.
		if ( !target.IsValid() || target == GameObject ) return false;
		var goal = RememberedGoal( target, out bool heard );
		if ( !goal.HasValue || (!heard && (_huntTarget != target || Time.Now >= _pursuitUntil)) ) return false;
		if ( !LivingActor( target ) || target.Tags.Has( "notarget" ) ||
			GetDisposition( target ) == Sandbox.Npcs.Disposition.Friendly ) return false;
		point = goal;
		return true;
	}

	void ClearPath()
	{
		_waypoint = _goal = null;
		_chasing = null;
		_searching = false;
	}
	void SetWaypoint( Vector3 p )
	{
		_waypoint = p;
		_progress = p.Distance( WorldPosition );
		_progressAt = Time.Now;
	}

	Vector3? Navigate( GameObject target )
	{
		var pos = WorldPosition;
		float now = Time.Now;
		_pursuing = false;
		if ( !target.IsValid() || _runFrom )
		{
			ClearPath();
			_pursuitUntil = 0;
			_recovering = false;
			_clearSince = null;
			return null;
		}
		if ( Visibility_ > 0 )
		{
			_huntTarget = target;
			_pursuitUntil = now + HuntMemory;
			if ( _recovering )
			{
				_clearSince ??= now;
				var prior = _waypoint ?? (_lastSeenEnemy == target ? _lastSeenPosition : null);
				if ( now - _clearSince < 0.25f && prior is { } p && p.Distance( pos ) > 20 )
				{
					_pursuing = true;
					return (p - pos).Normal;
				}
			}
			_recovering = false;
			_clearSince = null;
			_side = 0;
			ClearPath();
			return null;
		}
		_recovering = true;
		_clearSince = null;
		var memory = RememberedGoal( target, out bool heard );
		if ( _huntTarget != target && !heard ) return null;
		if ( now >= MathF.Max( _pursuitUntil, heard ? _heardUntil : 0 ) ) { ClearPath(); return null; }
		if ( memory is not { } goal ) return null;
		_pursuing = true;
		if ( _chasing != target || !_goal.HasValue || _goal.Value.Distance( goal ) > 32 )
		{
			_waypoint = null;
			_search = 0;
			_searching = false;
			_goal = goal;
			_chasing = target;
		}
		if ( _waypoint?.Distance( pos ) <= 20 ) _waypoint = null;
		if ( now < _scanAt ) return ((_waypoint ?? goal) - pos).Normal;
		_scanAt = now + 0.25f;
		if ( !_searching && pos.Distance( goal ) <= Math.Clamp( VisualRadius / 2 + 16, 32, 64 )
			&& Leg( pos, goal ) is { Hit: false, StartedSolid: false } ) { _searching = true; _waypoint = null; }
		if ( _waypoint is { } w )
		{
			float remaining = pos.Distance( w );
			if ( Leg( pos, w ) is { Hit: true } or { StartedSolid: true } || (remaining >= _progress - 4 && now - _progressAt > 4) )
			{
				_waypoint = null;
				_side = _side == 0 ? -1 : -_side;
			}
			else if ( remaining < _progress - 4 ) SetWaypoint( w );
		}
		if ( _searching )
		{
			if ( !_waypoint.HasValue )
			{
				var axis = (_search++ & 3) switch { 0 => Vector3.Forward, 1 => Vector3.Left, 2 => Vector3.Backward, _ => Vector3.Right };
				var point = goal + axis * 192;
				if ( Leg( pos, point ) is { Hit: false, StartedSolid: false } ) SetWaypoint( point );
			}
		}
		else if ( Leg( pos, goal ) is { StartedSolid: false } direct )
		{
			if ( !direct.Hit ) _waypoint = null;
			else
			{
				if ( _waypoint is { } next && Leg( pos, next ) is { Hit: true } or { StartedSolid: true } ) _waypoint = null;
				if ( !_waypoint.HasValue )
				{
					var rise = pos + Vector3.Up * Math.Clamp( VisualRadius + 64, 128, 256 );
					if ( Leg( pos, rise ) is { Hit: false, StartedSolid: false } && Leg( rise, goal ) is { Hit: false, StartedSolid: false } ) SetWaypoint( rise );
					else
					{
						var side = Side( direct.Normal );
						if ( _side == 0 ) _side = side.Dot( goal - pos ) >= 0 ? 1 : -1;
						int probe = _probe++ & 3;
						var candidate = pos + direct.Normal * 32 + side * ((probe < 2 ? 96 : 192) * (probe % 2 == 0 ? _side : -_side));
						if ( Leg( pos, candidate ) is { Hit: false, StartedSolid: false } ) SetWaypoint( candidate );
					}
				}
			}
		}
		return ((_waypoint ?? goal) - pos).Normal;
	}

	Vector3 Side( Vector3 v, float cutoff = 0.001f )
	{
		var side = v.Cross( Vector3.Up );
		return side.LengthSquared < cutoff ? Right : side.Normal;
	}
	Vector3 Away( DescentRobot peer )
	{
		var away = WorldPosition - peer.WorldPosition;
		return away.LengthSquared < 1 ? Right * (EntIndex < peer.EntIndex ? 1 : -1) : away.Normal;
	}

	bool LaneClear( Vector3 leg )
	{
		float lengthSquared = leg.LengthSquared;
		if ( lengthSquared < 1 ) return false;
		var origin = WorldPosition;
		float radius = VisualRadius;
		foreach ( var peer in Scene.GetAllComponents<DescentRobot>() )
		{
			var offset = peer.WorldPosition - origin;
			if ( offset.LengthSquared > 512 * 512 || !IsFriendlyRobot( peer ) ) continue;
			float fraction = Math.Clamp( offset.Dot( leg ) / lengthSquared, 0, 1 );
			float clearance = MathF.Min( radius + peer.VisualRadius, 384 ) + 16;
			if ( (offset - leg * fraction).LengthSquared < clearance * clearance ) return false;
		}
		return true;
	}

	Vector3 Crowd( Vector3 dir, GameObject target, Move mode )
	{
		var pos = WorldPosition;
		float now = Time.Now;
		if ( !target.IsValid() || mode is Move.Rest or Move.Recover )
		{
			_crowdPoint = _probePos = null;
			_separation = Vector3.Zero;
			_blocker = null;
			return dir;
		}
		var heading = dir.Normal;
		bool blocked = _friendlySightEnemy == target && now < _friendlySightUntil && _friendlySightBlocker.IsValid();
		if ( now >= _nextCrowd )
		{
			_nextCrowd = now + 0.25f;
			_blocker = null;
			_separation = Vector3.Zero;
			float best = 1, lane = 320;
			float radius = VisualRadius;
			float scanRadius = MathF.Min( radius + 384, 512 );
			foreach ( var peer in Scene.GetAllComponents<DescentRobot>() )
			{
				// Mirror the Lua sphere query before checking relationships.
				var offset = peer.WorldPosition - pos;
				if ( offset.LengthSquared > scanRadius * scanRadius || !IsFriendlyRobot( peer ) ) continue;
				float distance = offset.Length;
				float gap = MathF.Min( radius + peer.VisualRadius, 384 );
				if ( distance < gap * best )
				{
					best = distance / gap;
					_separation = Away( peer ) * (1.25f + 1.75f * (1 - best));
				}
				float ahead = offset.Dot( heading );
				if ( dir.LengthSquared > 0.01f && distance >= gap && ahead > 0 && ahead < lane && (offset - heading * ahead).Length < gap + 32 )
				{ _blocker = peer; lane = ahead; }
			}
			if ( blocked && _friendlySightBlocker.WorldPosition.DistanceSquared( pos ) < 512 * 512 &&
				_friendlySightBlocker.GetComponent<DescentRobot>() is { } sight && IsFriendlyRobot( sight ) )
				_blocker = sight;
		}
		if ( _separation.LengthSquared > 0 )
		{
			_crowdPoint = _probePos = null;
			if ( (dir + _separation).LengthSquared > 0.001f ) return (dir + _separation).Normal;
		}
		if ( mode is Move.Retreat or Move.ChargeRetreat or Move.Evade ) return dir;
		if ( _crowdPoint is { } p && now < _crowdUntil && p.Distance( pos ) > 20 ) return (p - pos).Normal;
		_crowdPoint = null;
		bool Escape( Vector3 leg )
		{
			var tr = MovementHull( pos, pos + leg );
			if ( tr.Hit || tr.StartedSolid ) return false;
			_crowdPoint = pos + leg;
			_crowdUntil = now + 2.5f;
			return true;
		}
		if ( _blocker.IsValid() && now >= _laneAt && dir.LengthSquared > 0.01f )
		{
			_laneAt = now + 0.4f;
			if ( blocked && _friendlySightBlocker == _blocker.GameObject && _lastSeenEnemy == target
				&& _lastSeenPosition is { } known && known.Distance( pos ) > 1 ) heading = (known - pos).Normal;
			var side = Side( heading, 0.01f );
			var offset = _blocker.WorldPosition - pos;
			float gap = MathF.Min( VisualRadius + _blocker.VisualRadius, 384 );
			float lateral = offset.Dot( side );
			int sign = MathF.Abs( lateral ) < 8 ? (EntIndex < _blocker.EntIndex ? 1 : -1) : (lateral > 0 ? -1 : 1);
			for ( int i = 0; i < 2; i++, sign = -sign )
			{
				var leg = side * (sign * (gap + 48)) + heading * Math.Clamp( offset.Dot( heading ) - gap / 2, 0, 96 );
				if ( LaneClear( leg ) && Escape( leg ) ) return leg.Normal;
			}
		}
		if ( Visibility_ == 0 || now < _probeAt ) return dir;
		var prior = _probePos;
		_probePos = pos;
		_probeAt = now + 1;
		if ( !prior.HasValue || prior.Value.Distance( pos ) >= 4 ) return dir;
		var wall = MovementHull( pos, pos + dir * 96 );
		if ( wall.Hit )
		{
			if ( wall.Normal.LengthSquared <= 0.001f ) return dir;
			int sign = _stall;
			_stall *= -1;
			for ( int i = 0; i < 2; i++, sign = -sign )
			{
				var leg = wall.Normal * 48 + Side( wall.Normal ) * (sign * 96);
				if ( Escape( leg ) ) return leg.Normal;
			}
			return dir;
		}
		DescentRobot nearest = null;
		float rangeSquared = 160 * 160;
		foreach ( var peer in Scene.GetAllComponents<DescentRobot>() )
		{
			if ( peer == this || peer.Dead ) continue;
			float distanceSquared = pos.DistanceSquared( peer.WorldPosition );
			if ( distanceSquared >= rangeSquared ) continue;
			rangeSquared = distanceSquared;
			nearest = peer;
		}
		if ( nearest is null ) return dir;
		var escape = Away( nearest ) * 96 + dir * 48;
		return Escape( escape ) ? escape.Normal : dir;
	}
}

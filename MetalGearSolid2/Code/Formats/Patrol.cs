using System;
using System.Collections.Generic;
using System.Linq;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>Where a patrolling soldier is at some moment: his feet (MGS2 space, mm), his yaw (4096 a turn, 0 = +z) and whether he's walking.</summary>
public readonly record struct PatrolState( Vector3 Feet, float Yaw, bool Walking, int Action = 0 );

/// <summary>
/// A soldier walking his patrol route: from his start to the route's nearest point, then point to point, looping. At a
/// point with a wait he stands that long facing the way the point says; a wait of 65535 ("until something happens")
/// ends the patrol there. Walking speed is the walk motion's own: 2.7 m in 95 frames at 30 a second.
/// </summary>
public sealed class Patrol
{
	public const float WalkSpeed = 2700f / 95f * MarReader.FramesPerSecond;   // mm a second
	const float MinLeg = 100;

	readonly record struct Leg( Vector3 From, Vector3 To, float Start, float Duration, float Yaw, bool Walking, int Action = 0 );

	readonly List<Leg> _legs = new();
	readonly float _loopStart, _end;
	readonly bool _loops;

	public Patrol( HzxRoute route, Vector3 start, float startYaw )
	{
		var pts = route.Points;
		float t = 0, yaw = startYaw;
		var at = start;
		void Walk( Vector3 to )
		{
			float d = Vector3.Distance( at, to );
			if ( d < MinLeg ) return;
			yaw = YawTo( at, to );
			_legs.Add( new( at, to, t, d / WalkSpeed, yaw, true ) );
			t += d / WalkSpeed; at = to;
		}
		bool Stop( HzxRoutePoint p )   // false when the patrol ends here
		{
			if ( p.Wait == 0 ) return true;
			float facing = p.LookAt != Vector3.Zero && (p.LookAt.X != p.Position.X || p.LookAt.Z != p.Position.Z)
				? YawTo( p.Position, p.LookAt ) : p.Facing;
			if ( p.Wait >= 65535 ) { _legs.Add( new( at, at, t, float.PositiveInfinity, facing, false, p.Action ) ); return false; }
			_legs.Add( new( at, at, t, p.Wait / 60f, facing, false, p.Action ) );
			t += p.Wait / 60f; yaw = facing;
			return true;
		}

		if ( pts.Count == 0 ) { _legs.Add( new( start, start, 0, float.PositiveInfinity, startYaw, false ) ); _end = float.PositiveInfinity; return; }
		int first = Enumerable.Range( 0, pts.Count ).MinBy( i => Vector3.Distance( pts[i].Position, start ) );
		Walk( pts[first].Position );
		if ( !Stop( pts[first] ) ) { _end = float.PositiveInfinity; return; }
		_loopStart = t;
		for ( int n = 1; n <= pts.Count; n++ )
		{
			var p = pts[( first + n ) % pts.Count];
			Walk( p.Position );
			if ( !Stop( p ) ) { _end = float.PositiveInfinity; return; }
		}
		_end = t;
		_loops = _end - _loopStart > 0.01f;
		if ( !_loops ) _legs.Add( new( at, at, t, float.PositiveInfinity, yaw, false ) );   // nowhere to go: stand
	}

	/// <summary>Where he is <paramref name="seconds"/> after the map starts.</summary>
	public PatrolState At( float seconds )
	{
		float t = Math.Max( 0, seconds );
		if ( _loops && t >= _end ) t = _loopStart + ( t - _loopStart ) % ( _end - _loopStart );
		foreach ( var l in _legs )
			if ( t < l.Start + l.Duration || float.IsPositiveInfinity( l.Duration ) )
				return new( l.Walking ? Vector3.Lerp( l.From, l.To, Math.Clamp( ( t - l.Start ) / l.Duration, 0, 1 ) ) : l.From, l.Yaw, l.Walking, l.Action );
		var last = _legs[^1];
		return new( last.To, last.Yaw, false );
	}

	static float YawTo( Vector3 from, Vector3 to )
	{
		float yaw = MathF.Atan2( to.X - from.X, to.Z - from.Z ) * 4096f / MathF.Tau;
		return yaw < 0 ? yaw + 4096 : yaw;
	}
}

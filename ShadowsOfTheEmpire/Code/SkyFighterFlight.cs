using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class SkyFighters
{
	static float Wrapped( float x ) => x > 1000 ? x - 2000 : x < -1000 ? x + 2000 : x;

	void Exclude( Slot s )
	{
		var p = s.Point;
		if ( s.Role != 8 )
		{
			var d = p - origin;
			p = origin + new Vector3( Wrapped( d.x ), Wrapped( d.y ), Wrapped( d.z ) );
		}
		SkyWorld.Station( ref p, 1.5f, out _ );
		SkyWorld.Project( ref p, origin, origin + Vector3.Up * .1f, 50 );
		var a = new Vector3( 5800, 1306, 0 );
		SkyWorld.Project( ref p, a, new Vector3( 6000, -7000, 1000 ), 2000 );
		SkyWorld.Project( ref p, a, new Vector3( 4500, -8000, 0 ), 1000 );
		SkyWorld.Project( ref p, a, new Vector3( 7500, -8000, 0 ), 1000 );
		s.Point = p;
	}

	// 49AC13..49AF0C. Output the pre-turn horizontal heading gate.
	static float Steer( Slot s, Vector3 desired, float dt, bool blend )
	{
		var h = s.Heading;
		var right = new Vector3( h.y, -h.x, 0 ).Normal;
		float pitch = Math.Clamp( desired.z - h.z, -.1f, .1f );
		float cross = h.x * desired.y - h.y * desired.x;
		float dot = h.x * desired.x + h.y * desired.y;
		h = (h + Vector3.Cross( right, h ).Normal * (dt * pitch) - right * (1.2f * dt * cross)).Normal;
		if ( blend && h.Dot( desired ) > .8f ) h = (h + desired).Normal;
		var up = s.Up + (s.State == -1 ? -s.Rotation.Left * (s.Spin * dt) :
			new Vector3( -h.y * cross * .5f, h.x * cross * .5f, .1f ));
		s.Heading = h;
		s.Up = Vector3.Cross( Vector3.Cross( h, up ).Normal, h ).Normal;
		s.Rotation = Rotation.LookAt( h, s.Up );
		return dot;
	}

	void Flight( Slot s, float dt )
	{
		if ( s.Leader >= 0 )
		{
			var leader = slots[s.Leader];
			if ( leader.State < 0 || leader.Role != s.Role ) s.Leader = -1;
			else s.State = leader.State;
		}
		var target = origin;
		var facing = WorldRotation.Inverse * ship.WorldRotation.Forward;
		if ( s.State >= 0 && s.Npc.IsValid() )
		{
			s.Target = ImperialTargets.Nearest( s.Npc, WorldTransform.PointToWorld( s.Point*Unit ),
				Vector3.Zero, -1, 250*250*Unit*Unit, true, receivers: Receivers() );
			if ( s.Target.IsValid() && s.Target != ship )
			{
				target = WorldTransform.PointToLocal( ImperialTargets.Center( s.Target ) ) / Unit;
				facing = WorldRotation.Inverse * s.Target.WorldRotation.Forward;
			}
		}
		// Preserve flight and formation without steering at an ignored pilot.
		bool cruising = ImperialTargets.IgnorePlayers && s.State >= 0 && !s.Target.IsValid();
		var delta = cruising ? s.Heading * 1200 : target - s.Point;
		var want = delta;
		switch ( s.State )
		{
			case 0:
				want.z += want.z > 0 ? -50 : 50;
				if ( want.LengthSquared < 4500 )
				{
					s.State = 2;
					if ( Chase && Roll() > .3f ) { s.State = 3; s.Turn = 10 + 10*Roll(); }
				}
				break;
			case 2:
				want += facing * 1200;
				want.z -= s.Shift;
				if ( want.LengthSquared < 4000 ) s.State = 0;
				break;
			case 3:
				float side = (s.Index & 1) != 0 ? 1 : -1;
				want = new Vector3( .125f*delta.x - side*delta.y, .125f*delta.y + side*delta.x, delta.z + s.Shift );
				if ( (s.Turn -= dt) <= 0 ) { s.State = 2; s.Shift = (2*Roll()-1)*100; }
				break;
			default:
				want.z += s.Shift;
				break;
		}
		if ( s.State is 0 or 2 )
		{
			s.State = 0;
			s.Shift = Chase ? (s.Index%2 == 1 ? 50 : -50) : 0;
			if ( !Chase && delta.LengthSquared > 800*800 && delta.Normal.Dot( s.Heading ) < -.2f )
			{
				s.State = 3;
				s.Turn = 10 + 10*Roll();
				s.Shift = 1000*Roll()-500;
			}
		}
		float gate = Steer( s, cruising ? s.Heading : want.Normal, dt, Chase && want.LengthSquared > 40000 );
		if ( s.Leader < 0 ) s.Point += s.Heading * ((Chase ? 250 : 400) * dt);
		else
		{
			var lead = slots[s.Leader];
			s.Rotation = lead.Rotation;
			s.Heading = lead.Heading;
			s.Up = lead.Up;
			s.Point = lead.Point - lead.Rotation.Left * s.Formation.x + lead.Heading * s.Formation.y + Vector3.Up * s.Formation.z;
		}
		if ( s.State < 0 ) return;
		if ( Contact( s ) || cruising ) return;
		delta = target - s.Point;
		if ( gate > 0 && delta.LengthSquared < 62500 && s.Role != 8 ) Shoot( s, delta, dt );
	}

	static Vector3 Offset( Rotation rotation, Vector3 delta ) =>
		rotation.Forward * delta.y - rotation.Left * delta.x + rotation.Up * delta.z;

	void Path( Slot s, float dt )
	{
		bool bomb = s.Role == 32;
		if ( bomb && s.State >= 0 && (s.Remaining -= dt) <= s.Delay * .1f )
		{
			if ( !ImperialTargets.IgnorePlayers ) Damage( s.Body, ship, 120, ship.WorldPosition );
			Kill( s, true );
			return;
		}
		float scale = bomb ? s.Remaining / s.Delay : 1;
		var course = mission.Course;
		s.Cursor.Move( course, s.Rate, dt );
		var (pos, rot) = course.Sample( s.Cursor.Node, s.Cursor.Fraction );
		s.Rotation = rot;
		s.Point = pos / Unit;
		var aim = origin + Offset( WorldRotation.Inverse * ship.WorldRotation, s.Ahead * scale );
		float projection = (aim - s.Point).Dot( rot.Forward );
		s.Rate = Math.Min( mission.ChaseSpeed * 3, mission.ChaseSpeed + projection / 300 );
		s.Point += Offset( rot, s.Offset * scale );
		if ( Math.Abs( projection ) < 30 )
		{
			s.Phase = (s.Phase + dt * 360 / s.Weave.y) % 360;
			s.Swing = (s.Swing + dt * 360 / s.Weave.w) % 360;
		}
		s.Point.z += s.Weave.x * scale * MathF.Sin( s.Phase * (MathF.PI/180) );
		s.Point -= rot.Left * (s.Weave.z * scale * MathF.Sin( s.Swing * (MathF.PI/180) ));
		if ( s.State == -1 )
		{
			s.Turn += s.Spin * dt * 70;
			s.Rotation *= Rotation.FromRoll( s.Turn );
			return;
		}
		s.Turn = 0;
		if ( bomb || Contact( s ) || ImperialTargets.IgnorePlayers || Math.Abs( projection ) >= 10 ) return;
		if ( s.Delay > 0 ) { s.Delay -= dt; return; }
		s.Delay = 3 + Roll()*2;
		foreach ( var b in slots )
		{
			if ( b.Role != 32 || b.State != -2 ) continue;
			b.Offset = s.Offset;
			b.Ahead = s.Ahead;
			b.Weave = s.Weave;
			b.Phase = s.Phase;
			b.Swing = s.Swing;
			b.Cursor = s.Cursor;
			b.Rate = s.Rate;
			b.Point = s.Point;
			b.Rotation = s.Rotation;
			b.Delay = b.Remaining = 10;
			Spawn( b, 0 );
			BombWarning = 2.2f;
			break;
		}
	}
}

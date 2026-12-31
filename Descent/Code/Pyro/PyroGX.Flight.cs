using System;

namespace Descent;

public sealed partial class PyroGX
{
	// FIX.ASM fixmul is an arithmetic shift. Signed division truncates toward zero.
	// Keep input times, thrust, velocity increments, partial steps and turn angles in 16.16.
	const int One = 65536;
	static int Mul( int a, int b ) => (int)(((long)a * b) >> 16);
	static int Div( int a, int b ) => (int)(((long)a << 16) / b);
	static int Fixed( float value ) => (int)(value * One);

	// PHYSICS.C do_physics_sim_rot and do_physics_sim use the same 64 Hz impulse order.
	static int Integrate( int v, int force, int mass, int drag, int frame )
	{
		int accel = Mul( force, Div( One, mass ) );
		const int step = One / 64;
		while ( frame >= step )
		{
			v = Mul( v + accel, One - drag );
			frame -= step;
		}
		int k = frame * 64;
		return Mul( v + Mul( accel, k ), One - Mul( k, drag ) );
	}

	int _rollUnits;
	void Fly( PigFile.ShipData ship, int frame, bool active )
	{
		// CONTROLS.C. Compute thrust before applying this frame's rotation. The source
		// orientation's right axis and positive heading/bank have opposite s&box signs.
		int mass = Fixed( ship.Mass ), drag = Fixed( ship.Drag );
		int linear = Div( Fixed( ship.Thrust ), frame ), angular = Div( Fixed( ship.RotThrust ), frame );
		int forward = (int)(_move.x * frame), right = (int)(-_move.y * frame), up = (int)(_move.z * frame);
		// fix_fastsincos uses the high byte of GameTime and a 14-bit sine sample.
		float phase = (_flightTicks & 63) * (MathF.Tau / MineClock.Hz);
		// Local flight preference: one quarter of CONTROLS.C's automatic bob.
		// Keep the retail period and the pilot's vertical thrust independent.
		int wiggle = active ? Mul( (int)MathF.Round( MathF.Sin( phase ) * 16384 ) * 4, Fixed( ship.Wiggle ) / 4 ) : 0;
		float Translate( float v, float f, float r, float u )
		{
			int thrust = Mul( Fixed( f ), forward ) + Mul( Fixed( r ), right ) + Mul( Fixed( u ), up );
			int speed = Fixed( v / Scale ) + Mul( Fixed( u ), wiggle );
			return Integrate( speed, Mul( thrust, linear ), mass, drag, frame ) * (Scale / One);
		}
		var rot = WorldRotation;
		_velocity = new( Translate( _velocity.x, rot.Forward.x, rot.Right.x, rot.Up.x ),
			Translate( _velocity.y, rot.Forward.y, rot.Right.y, rot.Up.y ),
			Translate( _velocity.z, rot.Forward.z, rot.Right.z, rot.Up.z ) );

		int Rotate( float v, float axis ) =>
			Integrate( Fixed( v ), Mul( (int)(axis * frame), angular ), mass, drag * 5 / 2, frame );
		int pitch = Rotate( _spin.x, _turn.x ), heading = Rotate( -_spin.y, -_turn.y ), bank = Rotate( -_spin.z, -_turn.z );
		_spin = new Vector3( pitch, -heading, -bank ) / One;
		const float degrees = 360f / One;
		int desired = -Mul( heading, 0x2762 ), limit = Mul( 0x2000, frame );
		int next = _rollUnits + Math.Clamp( desired - _rollUnits, -limit, limit );
		// VECMAT.ASM vm_angles_2_matrix, with PHYSICS.C turnroll removed then reapplied.
		WorldRotation = rot * Rotation.FromRoll( _rollUnits * degrees )
			* Rotation.From( Mul( pitch, frame ) * degrees, -Mul( heading, frame ) * degrees, -Mul( bank, frame ) * degrees )
			* Rotation.FromRoll( -next * degrees );
		_rollUnits = next;
		Slide( frame / (float)One );
	}

	// LASER.C fusion/mega recoil, PHYSICS.C phys_apply_rot and physics_turn_towards_vector.
	void Recoil()
	{
		var forward = WorldRotation.Forward;
		_velocity -= forward * (128 * Scale / Data.Ship.Mass);
		float Jitter() => Game.Random.Int( -16384, 16383 ) / (float)One;
		var force = -forward * 8 + new Vector3( Jitter(), Jitter(), Jitter() );
		TurnFromForce( force );
	}

	void TurnFromForce( Vector3 force )
	{
		if ( force == Vector3.Zero ) return;
		var forward = WorldRotation.Forward;
		int magnitude = Fixed( force.Length ) / 8, mass = Fixed( Data.Ship.Mass );
		float rate = magnitude < One / 256 || magnitude < (mass >> 14) ? 4f
			: Math.Max( One / 2, Div( mass, magnitude ) ) / (float)One;
		float Turn( float delta, float old )
		{
			float v = ((delta + 540) % 360 - 180) / (rate * 360);
			if ( MathF.Abs( v ) < 1f / 16 ) v *= 4;
			return old * v < 0 && MathF.Abs( v ) < 1f / 8 ? v / 4 : v;
		}
		var target = Rotation.LookAt( force ).Angles();
		var from = Rotation.LookAt( forward ).Angles();
		_spin = new( Turn( target.pitch - from.pitch, _spin.x ), Turn( target.yaw - from.yaw, _spin.y ), 0 );
	}
}

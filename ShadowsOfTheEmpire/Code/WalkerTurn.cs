using System;

namespace ShadowsOfTheEmpire;

internal static class WalkerTurn
{
	// Trapezoidal integration with a speed limit and a braking distance.
	// Keep the current turn direction at the ambiguous 180 degree boundary.
	internal static float Step( ref float speed, float error, float dt, float limit, float ramp )
	{
		dt = Math.Clamp( dt, 0, .1f );
		if ( Math.Abs( error ) > 178 && speed * error < 0 ) error = MathF.CopySign( 360f, speed ) + error;
		float accel = limit / ramp;
		float desired = Math.Min( limit, MathF.Sqrt( 2 * accel * Math.Abs( error ) ) ) * Math.Sign( error );
		float next = speed + Math.Clamp( desired - speed, -accel * dt, accel * dt );
		float step = (speed + next) * .5f * dt;
		if ( step * error > 0 && Math.Abs( step ) >= Math.Abs( error ) )
		{
			speed = 0;
			return error;
		}
		speed = next;
		return step;
	}
}

using System;

namespace Source1;

/// <summary>Applies the motion controller of a trigger_vphysics_motion to each filtered body once per tick.</summary>
[Hide]
public sealed class PhysicsMotionTrigger : PlayerTrigger
{
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float GravityScale { get; set; } = 1;
	[Property] public float SpeedScale { get; set; } = 1;
	[Property] public float SpeedLimit { get; set; }
	[Property] public float LimitDelta { get; set; }
	[Property] public float SpinScale { get; set; } = 1;
	[Property] public float SpinLimit { get; set; }

	protected override bool TrackClientTouches => true;

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Disabled || Occupants.Count == 0 ) return;

		var acceleration = Acceleration + Scene.PhysicsWorld.Gravity * (GravityScale - 1);
		foreach ( var actor in Occupants )
		{
			if ( !actor.IsValid() || actor.GetComponent<Rigidbody>() is not { IsProxy: false, MotionEnabled: true } body ) continue;
			if ( body.Sleeping && acceleration.IsNearZeroLength ) continue;

			// Source limits the change per simulation step. A zero delta means
			// the entire excess speed is removed in a single step.
			var velocity = body.Velocity + acceleration * Time.Delta;
			var limited = velocity;
			if ( SpeedLimit > 0 && velocity.LengthSquared > SpeedLimit * SpeedLimit )
			{
				var limit = LimitDelta > 0 ? MathF.Max( SpeedLimit, velocity.Length - LimitDelta ) : SpeedLimit;
				limited = velocity.Normal * limit;
			}
			body.Velocity = limited + velocity * ((SpeedScale - 1) * Time.Delta);
			if ( SpinLimit > 0 || SpinScale != 1 )
			{
				var spin = body.AngularVelocity;
				var clamped = SpinLimit > 0 ? spin.ClampLength( SpinLimit ) : spin;
				body.AngularVelocity = clamped + spin * ((SpinScale - 1) * Time.Delta);
			}
		}
	}
}

using System;
using Sandbox;
using Sandbox.Movement;

namespace Prey.Maps;

/// <summary>How a player gets about where the station has no gravity: they float the way they look, Jump and Duck take them up and down, and its lifts carry them.</summary>
[Title( "Talos I Zero Gravity" ), Category( "Prey" ), Icon( "flutter_dash" ), Hide]
public sealed class StationFloat : MoveMode
{
	/// <summary>How fast a lift goes.</summary>
	const float LiftSpeed = 190;

	Vector3 carry;
	bool lift;

	public override bool AllowGrounding => false;
	public override bool AllowFalling => false;

	public override int Score( PlayerController controller ) => StationWorld.Floats( Scene, controller.WorldPosition + Vector3.Up * 30, out carry, out lift ) ? 50 : -1000;

	public override void UpdateRigidBody( Rigidbody body )
	{
		body.Gravity = false;
		body.LinearDamping = lift ? 4f : 1.6f;
		body.AngularDamping = 1f;
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		var wish = eyes * input;
		if ( Input.Down( "Jump" ) )
			wish += Vector3.Up;
		if ( Input.Down( "Duck" ) )
			wish += Vector3.Down;
		return base.UpdateMove( Rotation.Identity, wish );
	}

	public override void AddVelocity()
	{
		var body = Controller.Body;
		var wish = Controller.WishVelocity + carry * LiftSpeed;
		if ( wish.IsNearZeroLength )
			return;
		body.Velocity = body.Velocity.AddClamped( wish * (lift ? 0.25f : 0.08f), wish.Length );
	}
}

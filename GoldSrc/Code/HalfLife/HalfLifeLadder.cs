using Sandbox.Movement;

namespace GoldSrc.HalfLife;

[Hide]
public sealed class HalfLifeLadder : Component, Component.ITriggerListener
{
	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		var player = other.GetComponentInParent<PlayerController>();
		if ( player.IsValid() && !player.IsProxy && player.GetComponent<MoveModeLadder>() is not null )
			player.Components.GetOrCreate<HalfLifeLadderMove>();
	}
}

[Hide]
public sealed class HalfLifeLadderMove : MoveModeLadder
{
	private Vector3? _pushOff;

	public override int Score( PlayerController player ) =>
		ClimbingObject.IsValid() && ClimbingObject.GetComponent<HalfLifeLadder>().IsValid() ? Priority + 1 : -100;

	public override void OnJump()
	{
		_pushOff = ClimbingRotation.Backward * 270;
		foreach ( var ladder in Controller.Components.GetAll<MoveModeLadder>() )
		{
			if ( ladder != this && ladder.ClimbingObject == ClimbingObject ) ladder.OnJump();
		}
		base.OnJump();
	}

	public override void OnModeEnd( MoveMode next )
	{
		base.OnModeEnd( next );
		if ( _pushOff is not { } velocity ) return;
		// Apply the launch as the body leaves the ladder's damping.
		Controller.Body.Velocity = velocity;
		_pushOff = null;
	}
}

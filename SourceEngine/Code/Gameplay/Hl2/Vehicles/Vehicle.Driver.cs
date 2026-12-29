namespace Source1.Hl2;

public abstract partial class Vehicle
{
	PlayerController _seatedDriver;
	float _bodyAim;

	protected abstract string SteeringBone { get; }
	protected abstract Vector3 LeftGrip { get; } // Steering bone space
	protected abstract Vector3 LeftPedal { get; } // Seat space

	public override void UpdatePlayerAnimator( PlayerController controller, SkinnedModelRenderer renderer )
	{
		base.UpdatePlayerAnimator( controller, renderer );
		if ( !Renderer.TryGetBoneTransform( SteeringBone, out var wheel ) ) return;

		if ( _seatedDriver != controller )
		{
			ReleaseDriverPose();
			_seatedDriver = controller;
			// The seated move mode applies look angles after this callback. Let the head turn independently.
			_bodyAim = controller.AimStrengthBody;
			controller.AimStrengthBody = 0;
		}

		var grip = LeftGrip;
		var steering = renderer.WorldTransform.ToLocal( wheel );
		var left = steering.PointToWorld( grip );
		var right = steering.PointToWorld( grip.WithX( -grip.x ) );
		var hands = Rotation.LookAt( Vector3.Forward, Vector3.Forward.Cross( left - right ) ) * Rotation.FromRoll( 90 );
		var wrist = Vector3.Backward * 2;
		var feet = Rotation.FromPitch( -15 );
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "ik.hand_left", new Transform( left + wrist, hands ) );
		parameters.TrySet( "ik.hand_right", new Transform( right + wrist, hands ) );
		parameters.TrySet( "ik.foot_left", new Transform( LeftPedal, feet ) );
		parameters.TrySet( "ik.foot_right", new Transform( LeftPedal.WithY( -LeftPedal.y ), feet ) );
		SetDriverTargets( renderer, true );
	}

	static void SetDriverTargets( SkinnedModelRenderer renderer, bool enabled )
	{
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "ik.hand_left.enabled", enabled );
		parameters.TrySet( "ik.hand_right.enabled", enabled );
		parameters.TrySet( "ik.foot_left.enabled", enabled );
		parameters.TrySet( "ik.foot_right.enabled", enabled );
	}

	void ReleaseDriverPose()
	{
		if ( _seatedDriver.IsValid() )
		{
			_seatedDriver.AimStrengthBody = _bodyAim;
			if ( _seatedDriver.Renderer.IsValid() ) SetDriverTargets( _seatedDriver.Renderer, false );
		}
		_seatedDriver = null;
	}
}

namespace Source1.L4d;

/// <summary>Drives the authored first-person movement and aim poses.</summary>
public sealed class WeaponViewModel : ViewModel
{
	protected override bool InsertEndsWithAmmo => true;
	protected override bool UsesIdleGrid( SourceModelSequenceData idle ) => idle?.BlendAxes.Any( axis => axis.Parameter == "move_x" ) == true;
	float _stride;
	float _pitch;
	float? _laggedYaw;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( GetComponentInParent<PlayerController>() is not { } owner ) return;
		UpdateAim( owner );
		var velocity = owner.Velocity.WithZ( 0 );
		var speed = velocity.Length;
		var walk = owner.WalkSpeed;
		var run = owner.RunSpeed;
		var target = 0f;
		if ( walk > 0 && speed >= walk * 0.75f )
		{
			target = run > walk && speed > walk ? 0.5f + 0.5f * (speed - walk) / (run - walk) : 0.5f * speed / walk;
			target = target.Clamp( 0, 1 );
			if ( velocity.Normal.Dot( owner.EyeAngles.Forward.WithZ( 0 ).Normal ) < -0.1f ) target = -target;
		}
		var rate = System.MathF.Abs( target ) < System.MathF.Abs( _stride ) ? 2 : 1;
		_stride = _stride.Approach( target, rate * Time.Delta );
		SetPoseParameter( "move_x", _stride );
	}

	void UpdateAim( PlayerController owner )
	{
		var eyes = owner.EyeAngles;
		var pitch = Angles.NormalizeAngle( eyes.pitch ) / 90f;
		// Crouching keeps the arms low when looking down. The lit Molotov retains the standing pose.
		if ( WeaponClass != "weapon_molotov" && pitch > 0 )
		{
			var standing = owner.BodyHeight - owner.EyeDistanceFromTop;
			var crouched = owner.DuckedHeight - (owner.DuckedEyeDistanceFromTop ?? (owner.EyeDistanceFromTop - (owner.HideBodyInFirstPerson ? 0 : 8)));
			var height = owner.EyePosition.Distance( owner.WorldPosition );
			if ( standing > crouched ) pitch *= 2 * ((height - crouched) / (standing - crouched)).Clamp( 0, 1 ) - 1;
		}
		_pitch = _pitch.Approach( pitch, 10 * Time.Delta );
		SetPoseParameter( "ver_aims", _pitch );

		var yawDelta = Angles.NormalizeAngle( eyes.yaw - (_laggedYaw ?? eyes.yaw) );
		_laggedYaw = Angles.NormalizeAngle( eyes.yaw - yawDelta * 0.85f );
		SetPoseParameter( "hor_aims", (yawDelta / 90f).Clamp( -1, 1 ) );
	}
}

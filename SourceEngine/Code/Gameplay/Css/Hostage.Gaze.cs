using System;

namespace Source1.Css;

public sealed partial class Hostage
{
	SourceModelPoseParameterData _headYaw, _headPitch;
	float _yaw, _pitch, _lastBodyYaw;
	Vector3 _eyeOffset, _lookAt;
	TimeUntil _nextLook;
	ActorFace _face;

	void InitializeGaze( Model model )
	{
		var parameters = model.GetData<SourceModelPoseParameterData[]>() ?? [];
		_headYaw = parameters.FirstOrDefault( p => p.Name == "head_yaw" );
		_headPitch = parameters.FirstOrDefault( p => p.Name == "head_pitch" );
		_eyeOffset = (Renderer.GetAttachment( "eyes" )?.Position ?? EyePosition) - WorldPosition;
		_lastBodyYaw = WorldRotation.Yaw();
	}

	void UpdateGaze()
	{
		if ( _headYaw is null || _headPitch is null ) return;
		var eyes = WorldPosition + _eyeOffset;
		if ( Leader.IsValid() )
			_lookAt = CalculateEyePosition( Leader );
		else if ( _nextLook <= 0 )
		{
			_nextLook = Game.Random.Float( 3, 15 );
			var look = WorldRotation.Angles();
			look.yaw += Game.Random.Float( _headYaw.Min, _headYaw.Max );
			look.pitch += Game.Random.Float( _headPitch.Min, _headPitch.Max );
			_lookAt = eyes + look.Forward * 100;
		}

		var aim = Rotation.LookAt( _lookAt - eyes ).Angles();
		var bodyYaw = WorldRotation.Yaw();
		var yaw = Math.Clamp( Angles.NormalizeAngle( aim.yaw - bodyYaw ), _headYaw.Min, _headYaw.Max );
		var pitch = Math.Clamp( Angles.NormalizeAngle( aim.pitch ), _headPitch.Min, _headPitch.Max );
		var step = 130 * Time.Delta;
		// Counter the body's turn to keep the head facing its target.
		_yaw = Angles.NormalizeAngle( _yaw.Approach( yaw, step ) - (bodyYaw - _lastBodyYaw) );
		_pitch = _pitch.Approach( pitch, step );
		_lastBodyYaw = bodyYaw;
		_player.SetPoseParameter( "head_yaw", _yaw );
		_player.SetPoseParameter( "head_pitch", _pitch );
		if ( _face.IsValid() ) _face.EyeTarget = _lookAt;
	}
}

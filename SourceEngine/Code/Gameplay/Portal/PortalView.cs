using System;

namespace Source1.Portals;

/// <summary>Carry the first-person view between upright player hulls, including consecutive crossings.</summary>
[Hide]
public sealed class PortalView : Component, ICameraModifier
{
	PlayerController _player;
	Vector3 _eyeOffset, _viewVelocity;
	double _stepEnd, _lastUpdate;
	float _roll, _rollSpeed;
	const float RecoverySpeed = 100;

	internal void Transfer( PlayerController player, Rotation turn, Vector3 eyeFromCenter, float roll, Vector3 step )
	{
		player.GetComponent<ViewModelMotion>()?.Reorient( turn );

		// The eye cache can be a render frame behind. Sample the new upright
		// offset after ducking, at the same physics step as the hull.
		var currentEye = player.Mode?.CalculateEyeTransform().Position ?? player.WorldPosition;
		var offset = currentEye - (player.WorldPosition + player.BodyBox().Center);
		_eyeOffset = turn * (eyeFromCenter + _eyeOffset) - offset;
		_roll = Angles.NormalizeAngle( roll + _roll );
		_rollSpeed = 0;
		_player = player;
		_lastUpdate = Time.NowDouble;
		_stepEnd = _lastUpdate + Time.Delta;
		_viewVelocity = Time.Delta > 0 ? step / Time.Delta : default;
	}

	internal static float NearPlaneDiagonal( CameraComponent camera, float fov )
	{
		var size = camera.ScreenRect.Size;
		if ( size.x <= 0 || size.y <= 0 ) return 1;

		var ratio = camera.FovAxis == CameraComponent.Axis.Horizontal ? size.y / size.x : size.x / size.y;
		var slope = MathF.Tan( fov.DegreeToRadian() * 0.5f );
		return MathF.Sqrt( 1 + slope * slope * (1 + ratio * ratio) );
	}

	// Settle once in the player's current room before any opening redirects
	// the eye. This must be independent of the order the pairs were created.
	int ICameraModifier.CameraOrder => 149;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( _player is null || camera != Scene.Camera ) return;
		if ( !_player.IsValid() || _player.IsProxy || _player.ThirdPerson )
		{
			ResetView();
			return;
		}

		var now = Time.NowDouble;
		var dt = (float)Math.Max( 0, now - _lastUpdate );
		if ( dt > 0 )
		{
			_lastUpdate = now;
			// A slow frame can drop physics steps. Keep the eye moving at
			// the same rate as the simulated body when that happens.
			var physics = ProjectSettings.Physics;
			if ( physics.UseFixedUpdate ) dt = MathF.Min( dt, Scene.FixedDelta * physics.MaxFixedUpdates );
			_eyeOffset = _eyeOffset.Normal * MathF.Max( 0, _eyeOffset.Length - dt * RecoverySpeed );
			var up = (view.Rotation * Rotation.FromRoll( _roll )).Up;
			var target = up.z < 0.75f ? (_player.IsOnGround ? 240 : 120) : 60;
			_rollSpeed = _rollSpeed.Approach( target, 400 * dt );
			_roll = _roll.Approach( 0, _rollSpeed * dt );
		}

		// Only the camera interpolates the remainder of the crossing step.
		var remaining = (float)Math.Max( 0, _stepEnd - now );
		var offset = _eyeOffset - _viewVelocity * remaining;
		if ( !offset.IsNearZeroLength && ConstrainEye( camera, ref view, ref offset ) )
		{
			// Discard the blocked motion so the eye moves away with the player.
			_eyeOffset = offset;
			_stepEnd = now;
		}
		view.Position += offset;
		view.Rotation *= Rotation.FromRoll( _roll );
		if ( remaining == 0 && _roll == 0 && _eyeOffset.IsNearZeroLength ) ResetView();
	}

	// A rotated eye can reach outside the upright hull. The controller's
	// collision tags select the cut wall and the far side while travelling,
	// then the real wall again once the player is released.
	bool ConstrainEye( CameraComponent camera, ref CameraView view, ref Vector3 offset )
	{
		var start = view.Position;
		var diagonal = NearPlaneDiagonal( camera, view.FieldOfView );
		var radius = view.ZNear * diagonal;
		offset = ApproachWall( start, offset, MathF.Min( radius, diagonal ) );
		var hit = Sweep( start, offset, radius );
		if ( !hit.Hit && !hit.StartedSolid ) return false;

		// A long near plane can touch a wall well before the eye does.
		// Try the usual first-person clearance before moving the camera.
		if ( view.ZNear > 1 )
		{
			view.ZNear = 1;
			radius = diagonal;
			hit = Sweep( start, offset, radius );
			if ( !hit.Hit && !hit.StartedSolid ) return false;
		}

		if ( hit.StartedSolid )
		{
			offset = default;
			return true;
		}

		// Keep the motion along the contact plane. Check the new line
		// from the player as well, in case the slide cuts across a corner.
		var blocked = hit.Normal * (offset.Dot( hit.Normal ) * (1 - hit.Fraction));
		var slide = offset - blocked;
		var check = Sweep( start, slide, radius );
		offset = check.StartedSolid || check.Hit ? offset * hit.Fraction : slide;
		return true;
	}

	// When the eye protrudes past the side of the hull, look one body
	// width ahead. Ease toward the clearance at the leading edge of the
	// obstacle instead of jumping sideways on the first blocked frame.
	Vector3 ApproachWall( Vector3 start, Vector3 offset, float radius )
	{
		var width = _player.BodyRadius * 2;
		if ( offset.WithZ( 0 ).Length <= _player.BodyRadius ) return offset;

		var travel = (_player.Velocity * (offset.Length / RecoverySpeed)).ClampLength( width );
		if ( travel.IsNearZeroLength ) return offset;
		// Sweep the whole span. A thin panel can pass between the head
		// and the eye without either endpoint hitting its leading edge.
		var span = new Capsule( Vector3.Zero, offset, radius );
		var front = Trace( Scene.Trace.Capsule( span, start, start + travel ) );
		if ( !front.Hit || front.StartedSolid ) return offset;

		// Sample across the player's path at the face touched by the eye.
		var edge = start + travel * front.Fraction + travel.Normal * radius;
		var side = Sweep( edge, offset, radius );
		if ( !side.Hit || side.StartedSolid ) return offset;
		var blocked = side.Normal * (offset.Dot( side.Normal ) * (1 - side.Fraction));
		return offset - blocked * (1 - front.Fraction);
	}

	SceneTraceResult Sweep( Vector3 start, Vector3 delta, float radius ) =>
		Trace( Scene.Trace.Sphere( radius, start, start + delta ) );

	SceneTraceResult Trace( SceneTrace trace ) => trace
		.IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithCollisionRules( _player.Tags )
		.WithoutTags( PortalSurface.ShadowTag, "trigger", "water" ).Run();

	void ResetView()
	{
		_player = null;
		_eyeOffset = default;
		_roll = 0;
	}

	protected override void OnDisabled() => ResetView();
}

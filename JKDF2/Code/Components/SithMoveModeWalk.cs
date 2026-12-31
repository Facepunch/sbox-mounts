using System;
using Sandbox.Movement;

namespace SithEngine;

/// <summary>
/// Custom walk mode reproducing OpenJKDF2's walkplayer physics:
/// shared SurfDrag acceleration/deceleration, directional speed multipliers,
/// StaticDrag snap-to-zero on release, and grounded velocity rotation on yaw turns.
/// </summary>
[Hide]
public sealed class SithMoveModeWalk : MoveModeWalk
{
	public const float SurfDrag = 3.0f;
	public const float StaticDragSpeed = 90f;
	public const float AirDrag = 0.5f;
	public const float AirThrustScale = 0.3f;
	public const float StrafeScale = 0.7f;
	public const float BackScale = 0.5f;

	private float _lastYaw;
	private bool _hasLastYaw;

	internal bool PendingDetach { get; set; }

	public SithMoveModeWalk()
	{
		Priority = 5;
	}

	public override int Score( PlayerController controller ) => (!PendingDetach && Enabled) ? Priority : -100;

	public override void OnModeBegin()
	{
		base.OnModeBegin();
		_hasLastYaw = false;
	}

	public override void OnModeEnd( MoveMode next )
	{
		_hasLastYaw = false;
		base.OnModeEnd( next );
		if ( PendingDetach && IsValid )
			Destroy();
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		if ( !Controller.IsValid() )
			return Vector3.Zero;

		var flatEyes = (eyes.Angles() with { pitch = 0f, roll = 0f }).ToRotation();

		bool run = Input.Down( Controller.AltMoveButton );
		if ( Controller.RunByDefault )
			run = !run;

		float baseSpeed = (Controller.IsDucking && Controller.IsOnGround)
			? Controller.DuckedSpeed
			: (run ? Controller.RunSpeed : Controller.WalkSpeed);

		float fwd = Math.Clamp( input.x, -1f, 1f );
		if ( fwd < 0f )
			fwd *= BackScale;

		float left = Math.Clamp( input.y, -1f, 1f ) * StrafeScale;

		return (flatEyes.Forward * fwd + flatEyes.Left * left) * baseSpeed;
	}

	public override void AddVelocity()
	{
		var body = Controller.Body;
		if ( !body.IsValid() || !body.MotionEnabled )
			return;

		Controller.WishVelocity = Controller.WishVelocity.WithZ( 0f );
		var relVel = body.Velocity - Controller.GroundVelocity;
		float vertZ = relVel.z;
		var horiz = relVel.WithZ( 0f );
		var wish = Controller.WishVelocity.WithZ( 0f );
		float dt = Time.Delta;

		if ( Controller.IsOnGround )
		{
			float grip = Math.Clamp( Controller.GroundFriction * 1.25f, 0.25f, 1f );

			float eyeYaw = Controller.EyeAngles.yaw;
			if ( _hasLastYaw && horiz.LengthSquared > 1f )
			{
				float deltaYaw = NormalizeAngle( eyeYaw - _lastYaw );
				if ( MathF.Abs( deltaYaw ) > 0.001f )
					horiz = Vector3.Lerp( horiz, Rotation.FromYaw( deltaYaw ) * horiz, grip );
			}
			_lastYaw = eyeYaw;
			_hasLastYaw = true;

			bool hasInput = wish.LengthSquared > 1f;
			if ( !hasInput && horiz.Length < StaticDragSpeed * grip )
				horiz = Vector3.Zero;
			else
				horiz *= MathF.Max( 0f, 1f - SurfDrag * grip * dt );

			if ( hasInput )
				horiz += wish * (SurfDrag * grip * dt);

			var newVel = horiz.WithZ( vertZ );
			if ( Controller.GroundNormal.z > 0.01f && newVel.Dot( Controller.GroundNormal ) < 0f )
				newVel -= Vector3.Up * (newVel.Dot( Controller.GroundNormal ) / Controller.GroundNormal.z);

			body.Velocity = newVel + Controller.GroundVelocity;
			return;
		}

		_hasLastYaw = false;
		horiz *= MathF.Max( 0f, 1f - AirDrag * dt );

		if ( wish.LengthSquared > 1f )
		{
			float prevSpeed = horiz.Length;
			var next = horiz + wish * (SurfDrag * AirThrustScale * dt);
			float cap = MathF.Max( prevSpeed, wish.Length );
			if ( next.Length > cap )
				next = next.Normal * cap;
			horiz = next;
		}

		body.Velocity = horiz.WithZ( vertZ ) + Controller.GroundVelocity;
	}

	private static float NormalizeAngle( float deg )
	{
		deg %= 360f;
		if ( deg > 180f ) deg -= 360f;
		else if ( deg < -180f ) deg += 360f;
		return deg;
	}
}

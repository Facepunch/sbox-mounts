using System;

namespace Source1.R2;

/// <summary>
/// The pilot's jump and landing view punch, as client.dll does it:
/// <list type="bullet">
/// <item>Jump: punch = (2 + r, r, 0.9 + r/2) degrees (pitch, yaw, roll), each r a random −0.5..0.5
/// (viewpunchJumpX/Y/Z).</item>
/// <item>Landing, from the fall speed: below the speed of a viewkickFallDistMin-foot fall the scale is
/// speed / that speed; up to a viewkickFallDistMax-foot fall it lerps 1 → viewkickFallDistMaxScale; above, the max scale.
/// punch = scale · (2 + 0.75 r, 0, r) (viewpunchLandX/Z).</item>
/// <item>Each punch kicks the base punch spring's velocity by punch × 20 and the weapon punch spring's by
/// punch × 0.2 × 20.</item>
/// <item>The base punch is integrated at a fixed 0.0166 s step on the player's viewPunchSpring (punch_pilot: 65 / 9 per axis,
/// the viewpunch_base_spring* defaults too): angle += vel·dt (clamped ±89, ±179, ±89), vel ·= exp(−damping·dt),
/// vel −= stiffness·angle·dt; both zero once under 0.001. It turns the camera in full, and the
/// viewmodel, placed in the punched view, moves with it.</item>
/// </list>
/// </summary>
public sealed partial class Firearm
{
	const float PunchStep = 0.0166f;
	/// <summary>pilot_base.set (kept by the campaign's pilot_solo.set): fall heights in feet, and the scale at the higher.</summary>
	const float FallDistMin = 10, FallDistMax = 70, FallDistMaxScale = 12;
	/// <summary>A take-off faster than this upwards is a jump, not a step off a ledge.</summary>
	const float JumpSpeed = 50;

	Vector3 _punchAngle, _punchVelocity;
	float _punchTime;
	bool _wasGrounded = true;
	float _fallSpeed;

	void UpdatePunch()
	{
		if ( Owner is not { } player || !player.IsValid() ) return;
		var grounded = player.IsOnGround;
		if ( !grounded ) _fallSpeed = Math.Max( 0, -player.Velocity.z );
		if ( _wasGrounded && !grounded && player.Velocity.z > JumpSpeed )
			Punch( new Vector3( 2 + Random(), Random(), 0.9f + Random() * 0.5f ) );
		else if ( !_wasGrounded && grounded )
			Punch( LandingPunch( _fallSpeed ) );
		_wasGrounded = grounded;

		var spring = ViewKickSprings.Get( ContentMount, "punch_pilot" );
		_punchTime += Math.Min( Time.Delta, 0.25f );
		for ( ; _punchTime >= PunchStep; _punchTime -= PunchStep )
			StepPunch( ref _punchAngle, ref _punchVelocity, spring.HipStiffness, spring.HipDamping );

		static float Random() => System.Random.Shared.Float( -0.5f, 0.5f );
	}

	Vector3 LandingPunch( float speed )
	{
		var gravity = Scene.PhysicsWorld.Gravity.Length is > 0 and var g ? g : 750;
		float FallSpeed( float feet ) => MathF.Sqrt( gravity * 2 * 12 * feet );
		var (low, high) = (FallSpeed( FallDistMin ), FallSpeed( FallDistMax ));
		var scale = speed < low && low > 0 ? speed / low
			: speed > high ? FallDistMaxScale
			: high > low ? MathX.Lerp( 1, FallDistMaxScale, (speed - low) / (high - low) ) : 1;
		return scale * new Vector3( 2 + 0.75f * System.Random.Shared.Float( -0.5f, 0.5f ), 0, System.Random.Shared.Float( -0.5f, 0.5f ) );
	}

	void Punch( Vector3 punch )
	{
		_punchVelocity += punch * 20;
		_kickVelocity += punch * 0.2f * 20;
	}

	static void StepPunch( ref Vector3 angle, ref Vector3 velocity, Vector3 stiffness, Vector3 damping )
	{
		if ( angle.LengthSquared <= 0.001f && velocity.LengthSquared <= 0.001f )
		{
			angle = velocity = default;
			return;
		}
		angle += velocity * PunchStep;
		angle = new Vector3( Math.Clamp( angle.x, -89, 89 ), Math.Clamp( angle.y, -179, 179 ), Math.Clamp( angle.z, -89, 89 ) );
		velocity *= new Vector3( MathF.Exp( -damping.x * PunchStep ), MathF.Exp( -damping.y * PunchStep ), MathF.Exp( -damping.z * PunchStep ) );
		velocity -= stiffness * angle * PunchStep;
	}

	/// <summary>The base punch the camera turns by.</summary>
	Angles BasePunch => LocalPlayer ? new Angles( _punchAngle.x, _punchAngle.y, _punchAngle.z ) : Angles.Zero;
}

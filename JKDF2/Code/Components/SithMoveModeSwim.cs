using System;
using Sandbox.Movement;

namespace SithEngine;

/// <summary>
/// Swim mode reproducing OpenJKDF2 underwater physics (sithPhysics_UpdateUnderwaterThingPhysics +
/// sithControl_FreeCam): neutral buoyancy, 4x air drag, 0.6x thrust steered by look pitch, a surface
/// hold that floats the swimmer just under the waterline, and a jump out of the water from the surface.
/// The swimmer is "in water" when its thing origin is inside a water sector, exactly as in JKDF2.
/// </summary>
[Hide]
public sealed class SithMoveModeSwim : MoveMode
{
	/// <summary>Velocity scale used by the walk mode (JKU/s to units/s).</summary>
	private const float SpeedScale = 300f;

	/// <summary>Geometry scale (JKU to units) for the surface probe distances.</summary>
	private const float GeoScale = 400f;

	/// <summary>walkplayer maxthrust=2.0, scaled by 0.6 underwater.</summary>
	public const float SwimThrust = 2.0f * 0.6f * SpeedScale;

	/// <summary>Jump / crouch add maxthrust * 0.5 on Z, scaled by 0.6 underwater.</summary>
	public const float VerticalThrust = 1.0f * 0.6f * SpeedScale;

	/// <summary>walkplayer airdrag=0.5, multiplied by 4 underwater.</summary>
	public const float WaterDrag = 0.5f * 4.0f;

	/// <summary>Entering water multiplies vertical speed by 0.25 (sithThing_EnterWater).</summary>
	public const float EntryVerticalScale = 0.25f;

	/// <summary>Upward probe that detects the surface: 0.05 JKU.</summary>
	private const float SurfaceProbe = 0.05f * GeoScale;

	/// <summary>The swimmer floats until its origin is 0.01 JKU under the surface.</summary>
	private const float SurfaceRestDepth = 0.01f * GeoScale;

	/// <summary>Maximum rise rate while floating up to the surface: 0.2 JKU/s.</summary>
	private const float SurfaceRiseSpeed = 0.2f * GeoScale;

	/// <summary>Height of the JKDF2 thing origin above the controller's feet.</summary>
	public float OriginHeight { get; set; } = 46.84f;

	/// <summary>True while floating at the waterline (SITH_PF_ONWATERSURFACE).</summary>
	public bool OnSurface { get; private set; }

	/// <summary>Incremented each time the swimmer jumps out of the water from the surface.</summary>
	public int SurfaceJumpSerial { get; private set; }

	internal bool PendingDetach { get; set; }

	private Vector3 _thrust;
	private float _surfaceDepth;

	public override bool AllowGrounding => false;

	/// <summary>World position of the JKDF2 thing origin, the point that decides wet or dry.</summary>
	public Vector3 OriginPosition => Controller.WorldPosition + Vector3.Up * OriginHeight;

	public override int Score( PlayerController controller )
	{
		if ( PendingDetach || !Enabled )
			return -100;

		return SithWaterVolume.IsUnderwater( Scene, controller.WorldPosition + Vector3.Up * OriginHeight ) ? 20 : -100;
	}

	public override void OnModeBegin()
	{
		Controller.IsSwimming = true;
		OnSurface = false;
		_thrust = Vector3.Zero;

		if ( !Controller.IsProxy && Controller.Body.IsValid() )
			Controller.Body.Velocity = Controller.Body.Velocity.WithZ( Controller.Body.Velocity.z * EntryVerticalScale );
	}

	public override void OnModeEnd( MoveMode next )
	{
		Controller.IsSwimming = false;
		OnSurface = false;
		_thrust = Vector3.Zero;

		if ( PendingDetach && IsValid )
			Destroy();
	}

	public override void UpdateRigidBody( Rigidbody body )
	{
		// Player buoyancy is zero in JKDF2: no gravity underwater, and drag is applied in AddVelocity.
		body.Gravity = false;
		body.LinearDamping = 0f;
		body.AngularDamping = 1f;
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		if ( !Controller.IsValid() )
			return Vector3.Zero;

		float fwd = Math.Clamp( input.x, -1f, 1f );
		float left = Math.Clamp( input.y, -1f, 1f ) * SithMoveModeWalk.StrafeScale;

		// Look pitch steers the swim direction, except while floating at the surface.
		var steer = OnSurface ? (eyes.Angles() with { pitch = 0f, roll = 0f }).ToRotation() : eyes;
		var thrust = (steer.Forward * fwd + steer.Left * left) * SwimThrust;

		if ( Input.Down( "Jump" ) )
		{
			if ( OnSurface )
			{
				if ( Input.Pressed( "Jump" ) && Controller.JumpSpeed > 0f && Controller.Body.IsValid() )
				{
					// sithPlayerActions_JumpWithVel: vel.z += jumpSpeed and the surface flag is cleared.
					float jump = Controller.JumpSpeed * (Controller.IsDucking ? 0.7f : 1f);
					Controller.Body.Velocity += Vector3.Up * jump;
					OnSurface = false;
					SurfaceJumpSerial++;
				}
			}
			else
			{
				thrust += Vector3.Up * VerticalThrust;
			}
		}
		else if ( Input.Down( "Duck" ) )
		{
			thrust += Vector3.Down * VerticalThrust;
		}

		_thrust = thrust;

		// Terminal velocity for this thrust, for anything that reads WishVelocity.
		return thrust / WaterDrag;
	}

	public override void AddVelocity()
	{
		var body = Controller.Body;
		if ( !body.IsValid() || !body.MotionEnabled )
			return;

		float dt = Time.Delta;
		var vel = body.Velocity;

		vel -= vel * MathF.Min( dt * WaterDrag, 1f );
		vel += _thrust * dt;

		UpdateSurfaceState( vel );

		if ( OnSurface && _thrust.z >= 0f )
		{
			// Hold at the waterline: cancel slow upward drift, then float up to the rest depth.
			if ( vel.z > 0f && vel.z < SurfaceRiseSpeed )
				vel.z = 0f;

			float rise = _surfaceDepth - SurfaceRestDepth;
			if ( rise > 0f )
				vel.z += MathF.Min( rise / MathF.Max( dt, 0.001f ), SurfaceRiseSpeed );
		}

		body.Velocity = vel;
	}

	private void UpdateSurfaceState( Vector3 vel )
	{
		// The surface is only re-captured at low vertical speed (-2.0 .. 0.2 JKU/s), so a jump escapes it.
		if ( vel.z < -2.0f * SpeedScale || vel.z > 0.2f * SpeedScale + SurfaceRiseSpeed )
		{
			OnSurface = false;
			return;
		}

		var origin = OriginPosition;
		if ( !SithWaterVolume.TryGetDepthBelowSurface( Scene, origin, SurfaceProbe, out _surfaceDepth ) || _surfaceDepth > SurfaceProbe )
		{
			OnSurface = false;
			return;
		}

		// Dry space above only counts as a surface when it is open air, not the roof of a flooded tunnel.
		var roof = Scene.Trace.Ray( origin, origin + Vector3.Up * (_surfaceDepth + 2f) )
			.IgnoreGameObjectHierarchy( Controller.GameObject )
			.Run();
		OnSurface = !roof.Hit;
	}
}

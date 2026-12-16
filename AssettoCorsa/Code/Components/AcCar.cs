using System;

namespace AssettoCorsa;

/// <summary>
/// Drives a mounted car's prefab from its AC data: engine torque curve and gears from
/// `drivetrain.ini`/`engine.ini`, brake bias from `brakes.ini`, steering lock from
/// `car.ini`. Simplified arcade integration over engine <see cref="WheelJoint"/>s:
/// spin-motor torque/speed per driven wheel from requested rpm, auto shifting,
/// speed-sensitive nothing (lock is constant). Signs for motor speed/steering are
/// per WheelJoint convention — verified in-client.
/// </summary>
public sealed class AcCar : Component
{
	// Set by CarPrefabLoader at build time (plain fields, not properties).
	public CarData Data;
	public WheelJoint JointLF, JointRF, JointLR, JointRR;
	public GameObject[] WheelObjects;
	public GameObject BodyObject;
	/// <summary>Driver seat position local to the car root, sandbox units.</summary>
	public Vector3 SeatLocal;

	[Sync( SyncFlags.FromHost )] public float Throttle { get; set; }
	[Sync( SyncFlags.FromHost )] public float Brake { get; set; }
	[Sync( SyncFlags.FromHost )] public float Steer { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Handbrake { get; set; }

	int gear = 1; // 0 = reverse, 1..N forward
	float shiftCooldown;

	public Vector3 GetSeatWorldPosition() =>
		GameObject.WorldPosition + GameObject.WorldRotation * SeatLocal;

	bool IsDriven( bool front ) => Data.Traction switch
	{
		var t when t.Contains( "AWD" ) || t.Contains( "4WD" ) => true,
		var t when t.Contains( "FWD" ) => front,
		_ => !front, // RWD default
	};

	float GearRatio()
	{
		if ( gear <= 0 ) return Data.ReverseRatio;
		return Data.GearRatios[Math.Clamp( gear - 1, 0, Data.GearRatios.Length - 1 )];
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Data is null ) return;
		var dt = Time.Delta;
		shiftCooldown -= dt;

		var driven = new System.Collections.Generic.List<WheelJoint>();
		var all = new System.Collections.Generic.List<WheelJoint>();
		void Add( WheelJoint j, bool front ) { if ( j.IsValid() ) { all.Add( j ); if ( IsDriven( front ) ) driven.Add( j ); } }
		Add( JointLF, true ); Add( JointRF, true ); Add( JointLR, false ); Add( JointRR, false );
		if ( all.Count == 0 ) return;

		// Engine rpm from driven wheel spin (fallback: all wheels when none driven)
		var spinSource = driven.Count > 0 ? driven : all;
		var avgSpin = spinSource.Average( j => MathF.Abs( j.SpinSpeed ) );
		var ratio = GearRatio() * Data.FinalRatio;
		var wheelRpm = avgSpin * 60f / (2f * MathF.PI);
		var rpm = Math.Clamp( wheelRpm * MathF.Abs( ratio ), Data.IdleRpm, Data.LimiterRpm );
		if ( Throttle > 0f && wheelRpm < 50f )
			rpm = Data.IdleRpm + Throttle * (Data.LimiterRpm * 0.55f - Data.IdleRpm);

		// Reverse when braking from (near) standstill; forward again on throttle.
		if ( gear > 0 && Brake > 0.1f && avgSpin < 0.5f ) { gear = 0; shiftCooldown = 0.3f; }
		if ( gear == 0 && Throttle > 0.1f && avgSpin < 0.5f ) { gear = 1; shiftCooldown = 0.3f; }

		// Auto shift
		if ( shiftCooldown <= 0f && gear >= 1 )
		{
			if ( rpm > Data.LimiterRpm * 0.96f && gear < Data.GearRatios.Length ) { gear++; shiftCooldown = 0.35f; }
			else if ( rpm < Data.LimiterRpm * 0.38f && gear > 1 && Throttle > 0.2f ) { gear--; shiftCooldown = 0.35f; }
		}

		var torque = rpm >= Data.LimiterRpm * 0.99f ? 0f : Data.TorqueAt( rpm ) * Math.Max( Throttle, 0f );
		var wheelTorque = torque * ratio;
		var targetSpeed = ratio != 0f ? (rpm * 2f * MathF.PI / 60f) / ratio : 0f;

		foreach ( var j in all )
		{
			var front = j == JointLF || j == JointRF;
			var drivenWheel = IsDriven( front );
			j.EnableSpinMotor = true;
			j.SpinMotorSpeed = drivenWheel ? MathF.Sign( ratio ) * MathF.Abs( targetSpeed ) * Math.Clamp( Throttle, 0f, 1f ) : 0f;
			j.MaxSpinTorque = drivenWheel ? MathF.Abs( wheelTorque ) / Math.Max( driven.Count, 1 ) : 0f;
		}

		// Brakes: shared motor hold at speed 0 (front/rear by bias), handbrake locks rear.
		if ( Brake > 0f || Handbrake )
		{
			foreach ( var j in all )
			{
				var front = j == JointLF || j == JointRF;
				var share = front ? Data.BrakeFrontShare : 1f - Data.BrakeFrontShare;
				var brakeTorque = Data.BrakeMaxTorque * share * (front ? 1f : 0.5f);
				if ( !front && Handbrake ) brakeTorque = Math.Max( brakeTorque, Data.HandbrakeTorque );
				if ( brakeTorque <= 0f ) continue;
				var want = Math.Max( j.MaxSpinTorque, brakeTorque * Brake );
				j.MaxSpinTorque = want;
				if ( Brake > 0f ) j.SpinMotorSpeed = 0f;
			}
			if ( Handbrake )
			{
				if ( JointLR.IsValid() ) JointLR.SpinMotorSpeed = 0f;
				if ( JointRR.IsValid() ) JointRR.SpinMotorSpeed = 0f;
			}
		}

		// Steering (front joints; sign per WheelJoint convention, verify in-client)
		var angle = -Steer * Data.SteerLockDeg;
		if ( JointLF.IsValid() ) JointLF.TargetSteeringAngle = angle;
		if ( JointRF.IsValid() ) JointRF.TargetSteeringAngle = angle;
	}
}

/// <summary>Press E on the car to get in (GoldSrc TrainCab pattern).</summary>
[Hide]
public sealed class AcCarPressable : Component, Component.IPressable
{
	[Property] public AcCar Car { get; set; }

	bool IPressable.CanPress( Component.IPressable.Event e ) =>
		e.Source.IsValid() && Car.IsValid()
		&& e.Source.GetComponentInParent<AcCarDriver>()?.Car is not { } existing || e.Source.GetComponentInParent<AcCarDriver>()?.Car != Car;

	bool IPressable.Press( Component.IPressable.Event e )
	{
		var player = e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>() : null;
		if ( player is null || !Car.IsValid() ) return false;
		if ( player.GetComponentInParent<AcCarDriver>()?.Car == Car ) return false;
		Drive( player );
		return true;
	}

	[Rpc.Host]
	private void Drive( PlayerController player )
	{
		if ( !player.IsValid() || !Car.IsValid() ) return;
		if ( Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local) ) return;
		var driver = player.GetOrAddComponent<AcCarDriver>();
		if ( driver.Car.IsValid() ) return;
		driver.Car = Car;
		player.Network.Refresh( driver );
	}
}

/// <summary>Player-side driving: reads analog input while seated, sends it to the
/// host-owned <see cref="AcCar"/>, and holds the player at the driver seat.</summary>
[Hide]
public sealed class AcCarDriver : Sandbox.Movement.MoveModeWalk, PlayerController.IEvents
{
	[Sync( SyncFlags.FromHost )] public AcCar Car { get; set; }

	bool releasedUse;
	float lastThrottle, lastBrake, lastSteer;
	bool lastHandbrake;

	public override int Score( PlayerController controller ) => Car.IsValid() ? int.MaxValue : -1;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		if ( Car.IsValid() )
			GameObject.WorldPosition = Car.GetSeatWorldPosition();
		return Vector3.Zero;
	}

	void PlayerController.IEvents.PreInput()
	{
		if ( IsProxy ) return;
		if ( !Car.IsValid() )
		{
			releasedUse = false;
			return;
		}

		_releasedUseTracking();
		var move = Input.AnalogMove;
		var throttle = MathF.Max( move.y, 0f );
		var brake = MathF.Max( -move.y, 0f );
		var steer = move.x;
		var handbrake = Input.Down( "jump" );
		var leave = releasedUse && Input.Pressed( "use" );

		if ( leave || !SameInputs( throttle, brake, steer, handbrake ) )
			Command( throttle, brake, steer, handbrake, leave );
		Input.Clear( "use" );
	}

	bool SameInputs( float t, float b, float s, bool h ) =>
		MathF.Abs( t - lastThrottle ) < 0.01f && MathF.Abs( b - lastBrake ) < 0.01f
		&& MathF.Abs( s - lastSteer ) < 0.01f && h == lastHandbrake;

	void _releasedUseTracking()
	{
		releasedUse |= !Input.Down( "use" );
	}

	[Rpc.Host]
	private void Command( float throttle, float brake, float steer, bool handbrake, bool leave )
	{
		if ( Rpc.Caller is { } caller && caller != (Network.Owner ?? Connection.Local) ) return;
		if ( leave || !Car.IsValid() )
		{
			if ( Car.IsValid() )
			{
				Car.Throttle = 0f; Car.Brake = 0f; Car.Steer = 0f; Car.Handbrake = false;
			}
			Car = null;
			return;
		}
		Car.Throttle = throttle;
		Car.Brake = brake;
		Car.Steer = steer;
		Car.Handbrake = handbrake;
		lastThrottle = throttle; lastBrake = brake; lastSteer = steer; lastHandbrake = handbrake;
	}
}

using System;

namespace Source1.Hl2;

/// <summary>Four-wheel drive with independent suspension. Axle, engine and steering settings shared by jeep_test.txt and jalopy.txt.</summary>
public abstract partial class Jeep : Vehicle
{
	protected override (float PitchZero, float PitchLinear, float RollZero, float RollLinear) ViewCurve => (10, 45, 20, 90);

	protected override string SteeringBone => "Rig_Buggy.Steer_Wheel";
	protected override Vector3 LeftGrip => new( 7.5f, -0.8f, 1 );
	protected override Vector3 LeftPedal => new( 21, 6, 13 );

	private protected static void CreateJeep<T>( EntityPrefab prefab, string title, Vector3 seat, Vector3 eyes ) where T : Jeep, new()
	{
		var jeep = Create<T>( prefab, title, 1000, new( -30, 0, 12 ), seat, eyes );
		jeep.Body.GravityScale = 1.5f;

		// At full compression the suspension can't move any further. Let the solver carry hard
		// landings at the tread instead of letting the car fall onto its chassis.
		foreach ( var wheel in jeep.Wheels )
		{
			var stop = new GameObject( prefab.Root, true, "Suspension stop" );
			stop.LocalPosition = wheel.Top;
			stop.LocalRotation = Rotation.FromRoll( 90 );
			var tyre = stop.AddComponent<HullCollider>();
			tyre.Type = HullCollider.PrimitiveType.Cylinder;
			tyre.Height = wheel.Width;
			tyre.Radius = wheel.Radius;
			tyre.Friction = 0;
			tyre.Elasticity = 0;
		}
	}

	// Measure the tyre and both ends of its height pose on the model. The script's nominal
	// 18/22 inch drive radii don't describe the visible tread or the available travel.
	protected readonly record struct Wheel( float X, float Y, float Radius, float Width, float Compressed, float Extended )
	{
		public Vector3 Top => new( X, Y, Compressed );
		public float Stroke => Compressed - Extended;

		public float Pose( Plane support, Transform chassis )
		{
			var slope = support.Normal.Dot( chassis.Up );
			if ( slope < 0.5f ) return 1;
			return (support.GetDistance( chassis.PointToWorld( Top ) ) / (slope * Stroke)).Clamp( 0, 1 );
		}
	}

	protected abstract Wheel[] Wheels { get; }
	protected abstract (float Force, float MaxMph) Boost { get; }

	static readonly string[] Heights = ["vehicle_wheel_fl_height", "vehicle_wheel_fr_height", "vehicle_wheel_rl_height", "vehicle_wheel_rr_height"];
	static readonly string[] Spins = ["vehicle_wheel_fl_spin", "vehicle_wheel_fr_spin", "vehicle_wheel_rl_spin", "vehicle_wheel_rr_spin"];
	static readonly float[] Gears = [3.2f, 2.4f, 1.5f, 1, 0.84f];

	[Sync( SyncFlags.FromHost )] bool Boosting { get; set; }
	[Sync( SyncFlags.FromHost | SyncFlags.Interpolate )] Vector4 Suspension { get; set; }

	TimeUntil _boostEnd, _boostReady, _stalled;
	float _settled;
	float _turn;
	int _gear;
	Vector4 _spin;
	readonly Plane[] _supports = new Plane[4];

	public override void OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && damage.Tags.Has( "shock" ) && damage.Damage <= 10 )
		{
			_stalled = 2;
			base.OnDamage( new DamageInfo( damage.Damage * 0.1f, damage.Attacker, damage.Weapon )
			{
				Position = damage.Position, Origin = damage.Origin, Tags = new( damage.Tags )
			} );
			return;
		}
		base.OnDamage( damage );
	}

	protected override bool CanRun() => _stalled <= 0 && !SourceWaterMap.IsUnderwater( Scene, WorldTransform.PointToWorld( EnginePosition ) );

	protected override void Simulate()
	{
		var brake = !Running || Held( Controls.Brake );
		var throttle = brake ? 0 : Throttle;
		if ( throttle > 0 && Held( Controls.Boost ) && _boostReady <= 0 )
		{
			_boostEnd = 3;
			_boostReady = 6;
		}
		if ( throttle <= 0 ) _boostEnd = 0;
		Boosting = _boostEnd > 0;

		var speed = MathF.Abs( Body.Velocity.Dot( WorldRotation.Forward ) );
		var fast = ((speed / Mph - 14) / 6).Clamp( 0, 1 );
		var rate = (4 - 2 * fast) * (Boosting ? 1.7f : 1);
		_turn = _turn.Approach( Turn, rate * Time.Delta );
		var input = MathF.CopySign( MathF.Pow( MathF.Abs( _turn ), 1.4f ), _turn );
		var angle = input * (Boosting ? 11 : 50 - 32 * fast);
		Steering = angle / 50;
		var front = WorldRotation * Rotation.FromYaw( angle );
		var acceleration = EngineAcceleration( speed );
		for ( int i = 0; i < Wheels.Length; i++ )
			_supports[i] = SimulateWheel( i, i < 2 ? front.Forward : WorldRotation.Forward, throttle, brake, acceleration );
		Suspension = SuspensionPose();

		// As in Sandbox's FourWheelVehicle, stop applying spring forces once parked. A collision,
		// physgun grab or a new driver wakes the body normally.
		var parked = !IsOccupied && Suspension.x < 1 && Suspension.y < 1 && Suspension.z < 1 && Suspension.w < 1;
		var still = Body.Velocity.Length < 3 && Body.AngularVelocity.Length < 15f.DegreeToRadian();
		_settled = parked && still ? _settled + Time.Delta : 0;
		if ( _settled >= 1 )
		{
			_settled = 0;
			Body.Sleeping = true;
		}
	}

	// The rendered chassis interpolates between steps. Reuse each contact plane to keep the wheels
	// on the ground throughout that motion without repeating the sweeps at render frequency.
	Vector4 SuspensionPose()
	{
		var chassis = WorldTransform;
		var pose = new Vector4();
		for ( int i = 0; i < Wheels.Length; i++ )
			pose[i] = Wheels[i].Pose( _supports[i], chassis );
		return pose;
	}

	float EngineAcceleration( float speed )
	{
		// Wheel speed in inches/s, average driven radius 20 inches, final drive 4.56.
		const float axle = 4.56f;
		var rpm = speed / 20 * (60 / MathF.Tau) * axle * Gears[_gear];
		if ( rpm > 3800 && _gear < Gears.Length - 1 ) ++_gear;
		else if ( rpm < 1600 && _gear > 0 ) --_gear;

		const float torque = 350 * 745.7f / (4200 * MathF.Tau / 60);
		var force = torque * axle * Gears[_gear] / (20 * 0.0254f);
		// Source ramps torque boost in with speed and backs it off while steering.
		if ( Boosting )
		{
			var speedFactor = 0.1f + 0.9f * (speed / (35 * Mph)).Clamp( 0, 1 );
			var turnFactor = 1 - MathF.Abs( Steering ) * 0.95f;
			force *= MathF.Max( 1, 2 * Boost.Force * speedFactor * turnFactor );
		}
		return force / Body.Mass / 0.0254f;
	}

	Plane SimulateWheel( int index, Vector3 heading, int throttle, bool brake, float acceleration )
	{
		var front = index < 2;
		var wheel = Wheels[index];
		var up = WorldRotation.Up;
		var axle = up.Cross( heading );
		var top = WorldTransform.PointToWorld( wheel.Top );

		// Sweep the whole tread so the wheel starts climbing a kerb before the axle reaches it.
		var fall = MathF.Max( 0, -Body.GetVelocityAtPoint( top ).Dot( up ) ) * Time.Delta;
		var hit = Scene.Trace.Cylinder( wheel.Width, wheel.Radius, top + up * wheel.Radius, top - up * (wheel.Stroke + fall) )
			.Rotated( Rotation.LookAt( heading, axle ) ).UseHitPosition()
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "water" ).Run();
		var slope = hit.Normal.Dot( up );
		if ( !hit.Hit || hit.StartedSolid || slope < 0.5f ) return default;

		// Solve against the contact plane, excluding the sweep's collision margin.
		var tilt = MathF.Abs( hit.Normal.Dot( axle ) ).Clamp( 0, 1 );
		var support = wheel.Radius * MathF.Sqrt( 1 - tilt * tilt ) + wheel.Width * 0.5f * tilt;
		var plane = new Plane( hit.HitPosition + hit.Normal * support, hit.Normal );
		var extension = plane.GetDistance( top ) / slope;
		if ( extension > wheel.Stroke ) return plane;

		var center = top - up * extension;
		var across = (axle - hit.Normal * axle.Dot( hit.Normal )).Normal;
		var point = hit.HitPosition - across * (hit.HitPosition - center).Dot( across );
		var velocity = ContactVelocity( hit.Body, point );

		// Each spring supports a quarter of the chassis at half travel, even on the short rear struts.
		var gravity = Scene.PhysicsWorld.Gravity.Length * Body.GravityScale;
		var stiffness = 2 * gravity / wheel.Stroke;
		var damping = 1.4f * MathF.Sqrt( stiffness );
		var load = (stiffness * (wheel.Stroke - extension) - damping * velocity.Dot( hit.Normal )).Clamp( 0, gravity * 5 );
		var traction = TyreForce( front, heading, hit.Normal, velocity, load, throttle, brake, acceleration );
		ApplyContact( hit.Body, point, hit.Normal * load + traction );
		return plane;
	}

	Vector3 TyreForce( bool front, Vector3 heading, Vector3 normal, Vector3 velocity, float load, int throttle, bool handbrake, float acceleration )
	{
		// Drag alone always leaves some downhill velocity. Locked tyres also oppose the
		// component of gravity along the road, up to the available static friction.
		if ( !Running )
		{
			var stop = -Scene.PhysicsWorld.Gravity * Body.GravityScale - velocity * 12;
			return (stop - normal * stop.Dot( normal )).ClampLength( load * 1.25f );
		}

		var lateral = normal.Cross( heading ).Normal;
		var longitudinal = lateral.Cross( normal );
		var speed = velocity.Dot( longitudinal );
		var limit = (throttle < 0 ? 14 : Boosting ? Boost.MaxMph : 35) * Mph;
		var braking = throttle * speed < -30 || handbrake;
		var drive = 0f;
		if ( braking )
			drive = (-speed * 12).Clamp( -650, 650 ) * (front ? 0.8f : 1.2f);
		else if ( throttle != 0 )
		{
			var accel = acceleration * (front ? 0.6f : 1.4f);
			drive = (throttle * limit - speed).Clamp( -accel / 4, accel / 4 ) * 4;
		}
		else
			drive = -speed * 0.35f;

		var grip = handbrake && !front ? 2 : 12;
		return (longitudinal * drive - lateral * velocity.Dot( lateral ) * grip).ClampLength( load * 1.25f );
	}

	protected override void Animate()
	{
		var speed = Body.Velocity.Dot( WorldRotation.Forward );
		var suspension = Networking.IsHost ? SuspensionPose() : Suspension;
		Animation.SetPoseParameter( "vehicle_guage", (MathF.Abs( speed ) / (50 * Mph)).Clamp( 0, 1 ) );
		for ( int i = 0; i < Wheels.Length; i++ )
		{
			var radius = Wheels[i].Radius;
			var velocity = speed - Body.AngularVelocity.Dot( WorldRotation.Up ) * Wheels[i].Y;
			_spin[i] = Angles.NormalizeAngle( _spin[i] + velocity / radius * Time.Delta * (360 / MathF.Tau) );
			Animation.SetPoseParameter( Heights[i], suspension[i] );
			Animation.SetPoseParameter( Spins[i], _spin[i] );
		}
	}
}

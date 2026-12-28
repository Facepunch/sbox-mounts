using System;

namespace Source1.Hl2;

/// <summary>Four hull probes support the airboat on land and water. The propeller provides thrust on either.</summary>
public sealed partial class Airboat : Vehicle
{
	protected override (float PitchZero, float PitchLinear, float RollZero, float RollLinear) ViewCurve => (25, 60, 90, 120);

	protected override string SteeringBone => "Airboat.Steer";
	protected override Vector3 LeftGrip => new( -11, -1.7f, 8 );
	protected override Vector3 LeftPedal => new( 20, 8, 13 );

	internal static void Build( EntityPrefab prefab ) =>
		Create<Airboat>( prefab, "Drive Airboat", 500, new( -5, 0, -10 ), new( -1, 0, 17 ), new( -11, 0.13f, 62.29f ) );

	const float Metre = 39.37f;
	static readonly Vector3[] Pontoons = [new( 63.36f, 35, 10.15f ), new( 63.36f, -35, 10.15f ), new( -56.64f, 29, 10.15f ), new( -56.64f, -29, 10.15f )];

	[Sync( SyncFlags.FromHost )] bool InWater { get; set; }
	float _spin, _rpm;
	bool? _blurred;
	TimeUntil _nextWake;

	public override void OnDamage( in DamageInfo damage )
	{
		if ( !damage.Tags.Has( "radiation" ) ) base.OnDamage( damage );
	}

	protected override void Simulate()
	{
		var speed = Body.Velocity.Dot( WorldRotation.Forward );
		var rate = Turn == 0 ? 8 : 8 - 5 * MathF.Min( 1, MathF.Abs( speed ) / (35 * Mph) );
		Steering = Steering.Approach( Turn, Time.Delta * rate );
		var up = WorldRotation.Up;
		var gravity = Scene.PhysicsWorld.Gravity.Length * Body.GravityScale;
		bool wet = false, grounded = false;
		foreach ( var pontoon in Pontoons )
		{
			var center = WorldTransform.PointToWorld( pontoon );
			var end = center - up * (10 + Travel);
			var hit = TraceGround( center + up * Travel, end );
			var ground = hit.Hit && !hit.StartedSolid && hit.Normal.Dot( up ) > 0.25f;
			var depth = SourceWaterMap.ExplosionDepth( Scene, end, 64 );
			if ( depth is > 0 && up.z > 0 && (!ground || end.z + depth.Value > hit.EndPosition.z) )
			{
				wet = true;
				var height = Travel - MathF.Min( depth.Value, Travel * 2 );
				var rise = Body.GetVelocityAtPoint( center ).z;
				var lift = (gravity - 48 * height - 10 * rise).Clamp( 0, gravity * 3 );
				Body.ApplyForceAt( center, Vector3.Up * (lift * Body.Mass * 0.25f) );
			}
			else if ( ground )
			{
				grounded = true;
				var height = (center - hit.EndPosition).Dot( up ) - 10;
				var load = (gravity - 100 * height - 14 * ContactVelocity( hit.Body, hit.EndPosition ).Dot( hit.Normal )).Clamp( 0, gravity * 5 );
				ApplyContact( hit.Body, hit.EndPosition, hit.Normal * load );
			}
		}

		InWater = wet;
		DriveFan( Throttle, speed, wet || grounded );
	}

	void DriveFan( int throttle, float speed, bool supported )
	{
		var forward = WorldRotation.Forward;
		var left = WorldRotation.Left;
		var side = Body.Velocity.Dot( left );
		var thrust = throttle * (throttle < 0 ? 7.5f : 11) * Metre;
		var limit = 34 * Mph;
		var drag = supported ? InWater ? 0.24f : 0.5f : 0.02f;
		if ( throttle != 0 )
			thrust = throttle * MathF.Min( MathF.Abs( thrust ), MathF.Max( 0, (limit - speed * throttle) * 4 + limit * drag ) );
		Body.ApplyForce( (forward * (thrust - speed * drag) - left * side * drag * 7) * Body.Mass );

		if ( !supported ) return;
		// The rudders work in the propeller's slipstream, even when the hull is stationary.
		var yaw = Body.AngularVelocity.Dot( WorldRotation.Up );
		var rudder = Steering * (throttle < 0 ? -1 : 1) * 1.9f;
		var force = left * ((rudder - yaw) * Body.Mass * 95);
		var center = Body.PhysicsBody.MassCenter;
		Body.ApplyForceAt( center + forward * 60, force );
		Body.ApplyForceAt( center - forward * 60, -force );
	}

	void UpdateWake()
	{
		if ( !InWater || _nextWake > 0 || Body.Velocity.Length < 60 ) return;
		_nextWake = 0.1f;
		for ( int i = 2; i < Pontoons.Length; i++ )
		{
			var point = WorldTransform.PointToWorld( Pontoons[i] ) + Vector3.Down * 24;
			if ( SourceWaterMap.ExplosionDepth( Scene, point, 64 ) is float depth && depth is > 0 and < 64 )
				FlatQuad.WaterRipple( point + Vector3.Up * depth, Vector3.Up, "hl2" );
		}
	}

	protected override void Animate()
	{
		AnimateGun();
		if ( !Application.IsDedicatedServer ) UpdateWake();
		var speed = (Body.Velocity.Length / (34 * Mph)).Clamp( 0, 1 );
		_rpm = _rpm.Approach( Running ? 180 + speed * 1200 : 0, Time.Delta * 750 );
		_spin = Angles.NormalizeAngle( _spin + Time.Delta * _rpm * 6 );
		var blur = _rpm > 300;
		if ( blur != _blurred )
		{
			Renderer.SetBodyGroup( "Prop_Solid", blur ? 0 : 1 );
			Renderer.SetBodyGroup( "Prop_Blur2", blur ? 1 : 0 );
			_blurred = blur;
		}
		Animation.SetPoseParameter( "Gauge", speed );
		Animation.SetPoseParameter( "Steer_Shock", 0 );
		Animation.SetPoseParameter( "Prop_Spin", _spin );
		Animation.SetPoseParameter( "Blur2_Spin", _spin );
	}
}

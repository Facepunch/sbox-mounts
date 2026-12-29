using System;

namespace Source1.Hl2;

/// <summary>Single-driver Source vehicles. The seat handles use, holstering and ejection.</summary>
public abstract partial class Vehicle : BaseChair
{
	[Property] public Rigidbody Body { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		yield return new( "hl2", EntityKind.Vehicle, "buggy", "Buggy", "models/buggy.mdl", "idle" )
		{
			Description = "Sprint to boost, jump to handbrake. Hold secondary fire to charge the Gauss cannon.",
			Build = Buggy.Build
		};
		yield return new( "hl2", EntityKind.Vehicle, "jalopy", "Jalopy", "models/vehicle.mdl", "idle" )
		{
			Description = "Half-Life 2: Episode Two. Sprint to boost, jump to handbrake.",
			Build = Jalopy.Build
		};
		yield return new( "hl2", EntityKind.Vehicle, "airboat", "Airboat", "models/airboat.mdl", "idle" )
		{
			Description = "Skims across water and land. Release primary fire to recharge the pulse gun.",
			Build = Airboat.Build
		};
	}

	private protected static T Create<T>( EntityPrefab prefab, string title, float mass, Vector3 center, Vector3 seat, Vector3 eyes )
		where T : Vehicle, new()
	{
		var root = prefab.Root;
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "vehicle" );
		GameObject Point( string name, Vector3 position ) => new( root, true, name ) { LocalPosition = position };

		// Imported models face +Y. Keep the seat and physics in the controller's +X forward frame.
		var chassis = Point( "Chassis", Vector3.Zero );
		chassis.LocalRotation = Rotation.FromYaw( -90 );
		// An animated child collider would rebuild its shapes and reset body interpolation every frame.
		prefab.AddModel( new GameObject( chassis, true, "Model" ), bones: true );
		prefab.Model.Collider = chassis.AddComponent<ModelCollider>();

		var body = root.AddComponent<Rigidbody>();
		body.MassOverride = mass;
		body.OverrideMassCenter = true;
		body.MassCenterOverride = center;
		body.CollisionEventsEnabled = true;

		var vehicle = root.AddComponent<T>();
		vehicle.Body = body;
		vehicle.Renderer = prefab.Renderer;
		vehicle.TooltipTitle = title;
		vehicle.AllowWeapons = false;
		vehicle.SitPose = AnimatorSitPose.ChairForward;
		vehicle.SeatPosition = Point( "Driver", seat );
		vehicle.EyePosition = Point( "Eyes", eyes );
		vehicle.YawRange = new( -180, 180 );
		vehicle.PitchRange = new( -89, 89 );
		vehicle.ExitPoints = [Point( "Left", new( -24, 76, 4 ) ), Point( "Right", new( -24, -76, 4 ) ), Point( "Rear", new( -143, 0, 4 ) )];
		return vehicle;
	}

	[Flags]
	protected enum Controls : ushort
	{
		Forward = 1, Reverse = 2, Left = 4, Right = 8, Boost = 16, Brake = 32, Fire = 64, Charge = 128, ThirdPerson = 256
	}

	PlayerController _driver, _localDriver;
	Controls _controls, _sent;
	protected bool Held( Controls key ) => (_controls & key) != 0;

	static Controls ReadControls()
	{
		Controls keys = 0;
		if ( Input.Down( "Forward" ) ) keys |= Controls.Forward;
		if ( Input.Down( "Backward" ) ) keys |= Controls.Reverse;
		if ( Input.Down( "Left" ) ) keys |= Controls.Left;
		if ( Input.Down( "Right" ) ) keys |= Controls.Right;
		if ( Input.Down( "Run" ) ) keys |= Controls.Boost;
		if ( Input.Down( "Jump" ) ) keys |= Controls.Brake;
		if ( Input.Down( "attack1" ) ) keys |= Controls.Fire;
		if ( Input.Down( "attack2" ) ) keys |= Controls.Charge;
		return keys;
	}

	protected override void OnUpdate()
	{
		var driver = GetOccupant();
		var local = driver.IsValid() && !driver.IsProxy && !Application.IsDedicatedServer ? driver : null;
		var changed = local != _localDriver;
		UpdateView( local );
		if ( local is not null )
		{
			var keys = ReadControls();
			if ( local.ThirdPerson ) keys |= Controls.ThirdPerson;
			var lights = Input.Pressed( "Flashlight" );
			if ( lights ) Input.Clear( "Flashlight" );
			if ( changed || keys != _sent || lights )
				Drive( local, (ushort)keys, lights );
			_sent = keys;
		}
		if ( _seatedDriver != driver ) ReleaseDriverPose();
		UpdateModel();
		if ( !Application.IsDedicatedServer ) UpdateEffects();
	}

	[Rpc.Host]
	void Drive( PlayerController player, ushort keys, bool lights )
	{
		if ( !player.IsValid() || player != GetOccupant() || (player.Network.Owner ?? Connection.Host) != Rpc.Caller ) return;
		SetDriver( player );
		_controls = (Controls)keys;
		if ( lights ) Headlights = !Headlights;
	}

	void SetDriver( PlayerController driver )
	{
		if ( _driver == driver ) return;
		_driver = driver;
		_controls = 0;
		OnDriverChanged( driver );
	}

	protected virtual void OnDriverChanged( PlayerController driver ) { }

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Body.IsValid() || !Body.PhysicsBody.IsValid() ) return;
		var driver = GetOccupant();
		_speedBeforeStep = Body.Velocity.Length;
		SetDriver( driver );

		if ( !driver.IsValid() ) Headlights = false;
		Running = driver.IsValid() && WorldRotation.Up.z > 0 && CanRun();
		Throttle = Running ? (Held( Controls.Forward ) ? 1 : 0) - (Held( Controls.Reverse ) ? 1 : 0) : 0;
		if ( Gun is not null ) AimWeapon( driver );
		if ( Body.MotionEnabled && (Running || !Body.Sleeping) )
			Simulate();
	}

	[Sync( SyncFlags.FromHost )] protected bool Running { get; private set; }
	[Sync( SyncFlags.FromHost )] protected bool Headlights { get; private set; }
	[Sync( SyncFlags.FromHost | SyncFlags.Interpolate )] protected float Steering { get; set; }

	[Sync( SyncFlags.FromHost )] protected int Throttle { get; private set; }
	protected int Turn => Running ? (Held( Controls.Left ) ? 1 : 0) - (Held( Controls.Right ) ? 1 : 0) : 0;
	protected virtual bool CanRun() => true;
	protected abstract void Simulate();

	protected sealed record WeaponMount( string BodyGroup, Vector3 Pivot, float Length, float Range, Vector2 Pitch, Vector2 Yaw )
	{
		public Vector2 Limit( Vector2 aim ) => new( aim.x.Clamp( Pitch.x, Pitch.y ), aim.y.Clamp( Yaw.x, Yaw.y ) );
	}

	protected virtual WeaponMount Gun => null;
	protected virtual void UpdateWeapon( PlayerController driver, bool clamped ) { }

	[Sync( SyncFlags.FromHost | SyncFlags.Interpolate )] protected Vector2 GunAngles { get; set; }

	void AimWeapon( PlayerController driver )
	{
		var clamped = false;
		if ( Running )
		{
			var aim = TargetAngles( SightLine( driver, Held( Controls.ThirdPerson ) ) );
			var limited = Gun.Limit( aim );
			clamped = limited != aim;
			GunAngles = MoveGun( GunAngles, limited );
		}
		UpdateWeapon( driver, clamped );
	}

	// Target the center of the view and resolve parallax from the gun pivot.
	Vector2 TargetAngles( Transform sight )
	{
		var target = TraceShot( sight.Position, sight.Forward ).EndPosition;
		var aim = Rotation.LookAt( WorldTransform.PointToLocal( target ) - Gun.Pivot ).Angles();
		return new( aim.pitch, aim.yaw );
	}

	protected virtual Vector2 MoveGun( Vector2 current, Vector2 target ) => target;

	// Physics and aiming must work before the animated muzzle attachment has caught up.
	protected (Vector3 Start, Rotation Aim) GetMuzzle()
	{
		var aim = WorldRotation * Rotation.From( GunAngles.x, GunAngles.y, 0 );
		return new( WorldTransform.PointToWorld( Gun.Pivot ) + aim.Forward * Gun.Length, aim );
	}

	// Source BULLET_IMPULSE converts grains to kg, feet/s to inches/s and exaggerates momentum by 3.5.
	protected static float BulletImpulse( float grains, float feetPerSecond ) =>
		grains * 0.00006478f * feetPerSecond * 12 * 3.5f * DamageForce.PushScale;

	protected SceneTraceResult TraceShot( Vector3 start, Vector3 direction, float range = 32768 ) =>
		Scene.Trace.Ray( start, start + direction * range ).IgnoreGameObjectHierarchy( GameObject ).AsBullet().Run();

	static readonly (string, bool)[] Idle = [("idle", true)];
	protected virtual (string, bool)[] Sequences => Idle;
	protected AnimationPlayer Animation { get; } = new();
	protected abstract void Animate();

	Model _model;
	float _steerPose;

	void UpdateModel()
	{
		if ( !Animation.Ensure( Renderer, Sequences, "idle" ) ) return;
		if ( Gun is not null && _model != Renderer.Model )
		{
			_model = Renderer.Model;
			Renderer.SetBodyGroup( Gun.BodyGroup, 1 );
		}

		// Source keeps 80% of the previous steering pose per simulation step. The model turns positive right.
		_steerPose = _steerPose.LerpTo( -Steering, 1 - MathF.Pow( 0.8f, Time.Delta / 0.015f ) );
		Animation.SetPoseParameter( "vehicle_steer", _steerPose );
		Animate();
		// Flush the Source pose parameters to AG2. The renderer evaluates the graph.
		Animation.Tick();
	}

	protected override void OnDisabled()
	{
		RestoreView();
		ReleaseDriverPose();
		StopEffects();
	}

	protected override void OnDestroy() => Animation.Dispose();
}

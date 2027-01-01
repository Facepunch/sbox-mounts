using System;

namespace CrueltySquad;

/// <summary>
/// A drivable Cruelty Squad vehicle (Scripts/new_vehicle.gd). Use it to get in: the driver is held in the seat and
/// drives with the movement keys, jump to brake, use again to get out by the side door. It handles the way the game's
/// does: speed builds by one unit a tick up to the top speed (half that in reverse) and bleeds off, the body eases
/// toward that speed, it only accelerates and steers with a wheel on the ground, steering builds up and settles, and
/// at speed it runs over anything that can be hurt for 200 damage. The engine buzzes, higher the faster it goes.
/// As in the game the driver is hidden (player.hide()) and the view is the vehicle's own camera (Car/Camera.current).
/// </summary>
public sealed partial class CrueltySquadVehicle : Component, Component.IPressable, ICameraModifier
{
	const float Unit = 39.3701f; // inches per metre: the game's numbers are metres

	[Property] public Vector3 Seat { get; set; }
	[Property] public Vector3 Exit { get; set; }

	/// <summary>Car/Camera in the vehicle's space, and its fov (Godot's, up and down: 121.4° for the car, 86° for the forklift).</summary>
	[Property] public global::Transform Camera { get; set; }
	[Property] public bool HasCamera { get; set; }
	[Property] public float CameraFov { get; set; } = 70;
	[Property] public List<Vector3> GroundProbes { get; set; } = [];
	[Property] public float GroundProbeLength { get; set; } = Unit;
	[Property] public float MaxSpeed { get; set; } = 30;
	[Property] public SoundEvent EngineSound { get; set; }

	/// <summary>SFX_Engine's place on the vehicle, under the bonnet.</summary>
	[Property] public Vector3 EnginePosition { get; set; }
	[Property] public Rigidbody Body { get; set; }

	/// <summary>
	/// What's seen of it. The game moves it 30 times a second (physics_fps) with nothing in between, and the driver's camera
	/// with it: so this and the camera are only put where the body is that often, while the body itself moves as s&box's do.
	/// </summary>
	[Property] public GameObject Visual { get; set; }

	const float Tick = 1 / 30f;
	global::Transform? _shown;
	float _sinceShown;

	/// <summary>Where it's seen to be.</summary>
	global::Transform Shown => _shown ?? WorldTransform;

	/// <summary>Whether a tick of the game's has come round, and the vehicle been moved on.</summary>
	bool Step()
	{
		_sinceShown += Time.Delta;
		if ( _shown is not null && _sinceShown < Tick )
			return false;
		_sinceShown = _sinceShown < Tick * 2 ? MathF.Max( _sinceShown - Tick, 0 ) : 0;
		_shown = WorldTransform;
		return true;
	}

	protected override void OnPreRender()
	{
		if ( Visual.IsValid() && _shown is { } shown )
			Visual.WorldTransform = shown;
	}

	PlayerController _driver;
	BaseInventoryItem _holstered;
	TimeSince _entered;
	float _speed;       // metres a second along the vehicle's forward
	float _turn;        // new_vehicle.gd's rot_target
	SoundHandle _engine;

	public bool InUse => _driver.IsValid();

	bool IPressable.CanPress( IPressable.Event e ) => !InUse && Driver( e ) is not null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( InUse || Driver( e ) is not { } driver )
			return false;

		_driver = driver;
		_entered = 0;
		_speed = 0;
		_turn = 0;

		// Hold the driver still in the seat: no walking, no looking about (the game drives from a camera fixed to
		// the car), no body, no collision with the vehicle, and the gun put away.
		driver.UseInputControls = false;
		driver.UseLookControls = false;
		if ( Inventory( driver ) is { } inventory )
		{
			_holstered = inventory.ActiveItem;
			if ( _holstered.IsValid() )
				inventory.Switch( null, true );
		}
		if ( driver.Body.IsValid() )
			driver.Body.MotionEnabled = false;
		if ( driver.ColliderObject.IsValid() )
			driver.ColliderObject.Enabled = false;
		SetDriverHidden( driver, true );

		return true;
	}

	readonly List<ModelRenderer> _hidden = [];

	/// <summary>player.hide() and its parent's (the arms and gun): the driver isn't seen at all while driving.</summary>
	void SetDriverHidden( PlayerController driver, bool hidden )
	{
		if ( hidden )
		{
			foreach ( var renderer in driver.GameObject.Root.Components.GetAll<ModelRenderer>( FindMode.EnabledInSelfAndDescendants ) )
			{
				renderer.Enabled = false;
				_hidden.Add( renderer );
			}
		}
		else
		{
			foreach ( var renderer in _hidden )
				if ( renderer.IsValid() )
					renderer.Enabled = true;
			_hidden.Clear();
		}
	}

	int ICameraModifier.CameraOrder => 10000;

	/// <summary>Car/Camera.current = true: the driver sees from the vehicle's own camera, fixed to it.</summary>
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !InUse || _driver.IsProxy || !HasCamera )
			return;

		view.Position = Shown.PointToWorld( Camera.Position );
		view.Rotation = Shown.Rotation * Camera.Rotation;

		// Godot's fov is up and down (keep_height).
		view.FieldOfView = CrueltySquadFov.FromVertical( camera, CameraFov );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( "Drive", "directions_car", "", true, this );

	static BaseInventoryComponent Inventory( PlayerController driver ) =>
		driver.GameObject.Root.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );

	static PlayerController Driver( IPressable.Event e ) =>
		e.Source?.GameObject?.Root?.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants );

	void GetOut()
	{
		var driver = _driver;
		_driver = null;
		StopEngine();

		if ( !driver.IsValid() )
			return;

		driver.WorldPosition = WorldTransform.PointToWorld( Exit );
		driver.UseInputControls = true;
		driver.UseLookControls = true;
		SetDriverHidden( driver, false );

		var holstered = _holstered;
		_holstered = null;
		if ( holstered.IsValid() && Inventory( driver ) is { } inventory )
			inventory.Switch( holstered, false );
		if ( driver.ColliderObject.IsValid() )
			driver.ColliderObject.Enabled = true;
		if ( driver.Body.IsValid() )
		{
			driver.Body.MotionEnabled = true;
			driver.Body.Velocity = Vector3.Zero;
		}
	}

	protected override void OnDisabled()
	{
		if ( InUse )
			GetOut();
	}

	protected override void OnUpdate()
	{
		var stepped = Step();
		if ( !InUse )
			return;

		// Use again to get out (not on the press that got us in).
		if ( _entered > 0.25f && !_driver.IsProxy && Input.Pressed( "use" ) )
		{
			GetOut();
			return;
		}

		_driver.WorldPosition = WorldTransform.PointToWorld( Seat );

		// Face where the vehicle faces (its forward is s&box -X), level: where the gun points on getting out.
		_driver.EyeAngles = new Angles( 0, WorldRotation.Backward.EulerAngles.yaw, 0 );

		UpdateEngine( stepped );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Body.IsValid() )
			return;

		// The game's is a KinematicBody: it makes no sound knocking or scraping against anything.
		if ( Body.PhysicsBody is { EnableCollisionSounds: true } physics )
			physics.EnableCollisionSounds = false;

		var dt = Time.Delta;
		var grounded = OnGround( out var normal );
		var velocity = Body.Velocity;
		if ( !IsProxy )
			Lean( normal, dt );

		if ( InUse && !_driver.IsProxy )
		{
			var ticks = dt / Tick; // the game adds 1 a physics tick

			if ( grounded )
			{
				if ( Input.Down( "jump" ) ) _speed = Lerp( _speed, 0, dt * 5 );
				if ( Input.Down( "forward" ) ) _speed = Math.Clamp( _speed + ticks, -MaxSpeed, MaxSpeed );
				if ( Input.Down( "backward" ) ) _speed = Math.Clamp( _speed - ticks, -MaxSpeed / 2, MaxSpeed );
			}

			_speed = Lerp( _speed, 0, dt );

			// The vehicle's forward is Godot +Z, which is s&box -X.
			var target = WorldRotation.Backward * _speed * Unit;
			var flat = velocity.WithZ( 0 );
			flat = flat.LerpTo( target.WithZ( 0 ), Math.Clamp( dt * 3, 0, 1 ) );
			velocity = flat.WithZ( velocity.z );

			if ( grounded )
			{
				if ( Input.Down( "left" ) ) _turn += _speed * dt * 0.1f;
				else if ( Input.Down( "right" ) ) _turn -= _speed * dt * 0.1f;
				_turn = Lerp( _turn, 0, dt * 2 );
				Body.AngularVelocity = Vector3.Up * _turn * 3;
			}

			Body.Velocity = velocity;

			if ( flat.Length > 15 * Unit )
				RunOver( flat );
		}
		else
		{
			// velocity = lerp(velocity, 0, delta * 3), gravity aside.
			var flat = velocity.WithZ( 0 ).LerpTo( Vector3.Zero, Math.Clamp( dt * 3, 0, 1 ) );
			Body.Velocity = flat.WithZ( velocity.z );
			if ( grounded )
				Body.AngularVelocity = Vector3.Zero;
		}
	}

	/// <summary>align_up(): it leans to the ground under it, a twentieth of the way a tick, and rights itself in the air.</summary>
	void Lean( Vector3 normal, float dt )
	{
		var ahead = WorldRotation.Forward;
		ahead -= normal * ahead.Dot( normal );
		if ( ahead.Length < 0.1f )
			return;
		var level = Rotation.LookAt( ahead.Normal, normal );
		if ( WorldRotation.Distance( level ) > 0.1f )
			WorldRotation = Rotation.Slerp( WorldRotation, level, 1 - MathF.Pow( 0.95f, dt / Tick ) );
	}

	/// <summary>Whether any wheel's ray finds ground, and which way that faces on the whole.</summary>
	bool OnGround( out Vector3 normal )
	{
		normal = Vector3.Up;
		if ( GroundProbes.Count == 0 )
			return true;

		var sum = Vector3.Zero;
		var grounded = false;

		foreach ( var probe in GroundProbes )
		{
			var start = WorldTransform.PointToWorld( probe );
			var tr = Scene.Trace.Ray( start, start + WorldRotation.Down * GroundProbeLength ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( !tr.Hit )
				continue;
			grounded = true;
			sum += tr.Normal;
		}

		if ( sum.Length > 0.1f )
			normal = sum.Normal;
		return grounded;
	}

	/// <summary>_on_Area_body_entered: at speed, anything hurtable in front takes 200 damage.</summary>
	void RunOver( Vector3 velocity )
	{
		var bounds = GameObject.GetBounds();
		var ahead = bounds.Translate( velocity.Normal * 16 );

		foreach ( var go in Scene.FindInPhysics( ahead ) )
		{
			if ( go.Root == GameObject.Root || (_driver.IsValid() && go.Root == _driver.GameObject.Root) )
				continue;

			foreach ( var target in go.Components.GetAll<IDamageable>( FindMode.EnabledInSelf ) )
			{
				var damage = new DamageInfo { Damage = 200, Position = go.WorldPosition, Origin = WorldPosition, Attacker = _driver?.GameObject };
				target.OnDamage( damage );
			}
		}
	}

	/// <summary>
	/// Every tick the game sets the pitch from the speed and plays the sound again from the start. It's a recording of mains
	/// hum, so only its first 30th of a second is ever heard, cut off and begun again, and that's what makes it a rasp.
	/// </summary>
	void UpdateEngine( bool ticked )
	{
		if ( EngineSound is null )
			return;

		if ( ticked && !_engine.IsValid() )
			_engine = Sound.Play( EngineSound, Shown.PointToWorld( EnginePosition ) );

		if ( _engine.IsValid() )
		{
			_engine.Position = Shown.PointToWorld( EnginePosition );
			if ( !ticked )
				return;

			// Standing still it's too slow to hear: the hum barely moves before it starts again.
			var pitch = (MathF.Abs( _speed ) + 0.01f) * 0.1f;
			var heard = pitch > 0.02f;
			_engine.Pitch = heard ? pitch : 1;
			_engine.Volume = heard ? EngineSound.Volume.FixedValue : 0;
			_engine.Time = 0;
		}
	}

	void StopEngine()
	{
		if ( _engine.IsValid() )
			_engine.Stop();
		_engine = default;
	}

	static float Lerp( float a, float b, float t ) => a + (b - a) * Math.Clamp( t, 0, 1 );
}

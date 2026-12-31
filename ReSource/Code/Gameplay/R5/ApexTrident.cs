using System;

namespace Respawn.R5;

/// <summary>
/// Hovercraft Trident physics, controls, and third-person chase camera:
/// - Camera-steered yaw (<c>hover_vehicle_strafe_enable = 1</c>, critically damped <c>SmoothCD</c> yaw tracking:
///   0.15s normal, 0.5s boosting) + WASD forward/reverse/strafe + Right-Click Freelook with smooth camera reset
/// - 4-point diamond sphere-swept hover suspension (<c>s_hoverWheelDirs</c>: front/rear/left/right) with exact
///   spring stiffness (0.5), drag (5.0), hover heights (38u driving, 10u parked), steep-slope slide, and crest/valley ground angles
/// - Acceleration-driven pitch/roll tilt (<c>0.01</c> fwd, <c>-0.0125</c> side) + critically damped <c>HoverVehicle_UpdateTilt</c> (0.4s)
/// - Look-ahead ramp/curb climber (<c>HoverVehicle_UpdateLookAhead</c> + <c>HoverVehicle_ApplyLookAheadAcceleration</c>)
/// - Hold-to-boost (Shift / LMB, camera-heading direction, 0.8->1.0 ramp, pitch decay, 5s tank, 5s partial cooldown, 0.5/s regen, head-on collision lockout)
/// - Spacebar hover-jump (600 u/s, 1.0s debounce) + hold-Space Type 3 mid-air hover-glide (0.9->0.4 thrust, 0.1/0.25 tightness, 5s max)
/// - Ctrl/C powerbrake / airbrake (1000 u/s^2 decel, braking animation &amp; viewpunch)
/// - Authentic 3P chase camera (<c>HoverVehicle_DriverCameraOffsetUpdate</c>, <c>HoverVehicle_FOV_Update</c>,
///   <c>GetCameraDistForScaledFov</c>, boost pullback, viewpunch, subtle speed camshake)
/// - Preserves 3-seat <see cref="BaseChair"/> layout (driver holstered, passengers can shoot, Sheila-on-Trident compatible),
///   Jump Pad / Gravity Cannon <see cref="Launch"/>, authentic thruster VFX, Miles audio, and 1/3 occupant damage sharing.
/// </summary>
[Title( "Apex Trident Hovercraft" )]
[Category( "Respawn" )]
public sealed class ApexTridentVehicle : Component, Component.IPressable, Component.IDamageable, ICameraModifier
{
	// ---- Exact Reworked Trident stats from sh_hover_vehicle.gnut ----
	private const float MaxSpeedForward = 800.0f;
	private const float MaxSpeedStrafe = 800.0f;
	private const float MaxSpeedReverse = 600.0f;
	private const float AccelForward = 850.0f;
	private const float AccelStrafe = 1000.0f;
	private const float AccelReverse = 750.0f;
	private const float DecelForward = 750.0f;
	private const float DecelStrafe = 750.0f;
	private const float DecelReverse = 750.0f;
	private const float DecelPowerBrake = 1000.0f;
	private const float AirAccel = 500.0f;
	private const float GlideAirAccel = 250.0f;
	private const float SideDrag = 0.3f;

	// ---- Boost / Jump / Glide tuning constants ----
	private const float BoostMinSpeed = 1000.0f;
	private const float BoostMaxSpeed = 1600.0f;
	private const float BoostDuration = 5.0f;
	private const float BoostPartialCooldown = 5.0f;
	private const float BoostRegenRate = 0.5f;
	private const float BoostDelayFullSpeed = 1.0f;
	private const float BoostPitchTolerance = 10.0f;
	private const float BoostPitchDecayHalfLife = 0.4f;
	private const float BoostMaxVertSpeed = 600.0f;
	private const float BoostVertJumpPadDelay = 1.0f;
	private const float BoostCollisionDelay = 1.0f;
	private const float BoostCollisionToleranceDeg = 55.0f;

	private const float JumpSpeed = 600.0f;
	private const float JumpDebounce = 1.0f;
	private const float GlidePostJumpDelay = 0.5f;
	private const float GlideDebounce = 1.0f;
	private const float GlideMaxDuration = 5.0f;
	private const float GlideMaxThrust = 0.9f;
	private const float GlideMinThrust = 0.4f;
	private const float GlideToMinThrustDuration = 2.5f;
	private const float GlideTightnessUp = 0.1f;
	private const float GlideTightnessDown = 0.25f;

	// ---- Suspension / Tilt / Yaw / Look-Ahead constants ----
	private const float SvGravity = 750.0f;
	private const float HoverGravityScale = 1.0f;
	private const float HoverHeightDriving = 38.0f;
	private const float HoverHeightParked = 10.0f;
	private const float SuspensionStiffness = 0.5f;
	private const float SuspensionDrag = 5.0f;
	private const float SuspensionRadius = 15.0f;
	private const float WheelOffset = 12.0f;
	private const float HullHalfLength = 98.0f;
	private const float HullHalfWidth = 61.0f;
	private const float HullCenterZ = 32.0f;
	private const float HullCapsuleRadius = 46.0f;
	private const float HullStepHeight = 28.0f;

	private const float YawSmoothTimeNormal = 0.15f;
	private const float YawSmoothTimeBoosting = 0.5f;
	private const float TiltSmoothTime = 0.4f;
	private const float TiltFromAccelFwd = 0.01f;
	private const float TiltFromAccelSide = 0.0125f;
	private const float TiltMaxDeg = 45.0f;
	private const float BankingScale = 0.4f;

	private const float LookAheadTime = 1.0f;
	private const float LookAheadMinSpeed = 200.0f;
	private const float LookAheadHeight = 200.0f;
	private const float LookAheadDownFrac = 0.25f;
	private const float LookAheadStepSize = 50.0f;
	private const float LookAheadAccelMax = 6500.0f;
	private const float LookAheadSpeedMax = 300.0f;

	// ---- Camera / FOV / CamShake constants ----
	private const float ViewClampMinPitch = -20.0f;
	private const float ViewClampMaxPitch = 40.0f;
	private const float CamOffsetHeightBase = 25.0f;
	private const float CamOffsetHeightSpeedDelta = 20.0f;
	private const float CamSmoothRate = 4.0f;
	private const float FreelookResetRate = 8.0f;
	private const float FovMin = 60.0f;
	private const float FovMax = 80.0f;
	private const float FovMaxBoosted = 100.0f;
	private const float SpeedBoostVisualMaxScale = 1.5f;
	private const float CamDistAtFov70 = 250.0f;
	private const float CamDistAtFov90 = 200.0f;
	private const float CamDistAtFov110 = 135.0f;
	private const float CamDistExtraForBoost = 100.0f;
	private const float ViewPunchBoostPitch = -6.0f;
	private const float ViewPunchBrakePitch = 3.0f;
	private const float BrakingThresholdSpeed = 30.0f;
	private const float BrakingThresholdThrottle = 0.5f;
	private const float JumpEffectMinTime = 0.35f;
	private const float GlideEffectIntensity = 0.85f;

	private BaseChair _driverSeat;
	private BaseChair _leftPassengerSeat;
	private BaseChair _rightPassengerSeat;
	private PlayerController _activeDriver;
	private bool _savedThirdPerson;
	private BaseInventoryItem _savedWeapon;
	private List<Sandbox.Movement.MoveModeWalk> _pausedWalkModes;

	private SkinnedModelRenderer _renderer;
	private PointLight _thrusterLight;

	// Authentic Trident ModelFX / BoostEffect / JumpEffect groups from cl__sh_hover_vehicle.gnut + HoverVehicle_MovementEffectsUpdate
	private readonly List<ApexVfxPlayer> _idleEngineVfx = [];
	private ApexVfxPlayer _brakeIdleLightVfx;
	private readonly List<ApexVfxPlayer> _forwardJetVfx = [];
	private readonly List<ApexVfxPlayer> _reverseJetVfx = [];
	private readonly List<ApexVfxPlayer> _turnLeftVfx = [];
	private readonly List<ApexVfxPlayer> _turnRightVfx = [];
	private readonly List<ApexVfxPlayer> _strafeLeftVfx = [];
	private readonly List<ApexVfxPlayer> _strafeRightVfx = [];
	private readonly List<ApexVfxPlayer> _brakingVfx = [];
	private readonly List<ApexVfxPlayer> _boostVfx = [];
	private ApexVfxPlayer _activeJumpVfx;
	private List<SoundHandle> _engineSounds = [];

	// ---- Core HoverVehicle Simulation State (1:1 with C_PlayerVehicle members) ----
	private Rigidbody _rb;
	private Vector3 _lastSimPos;
	private bool _hasSimPos;
	private TimeSince _externalPhysicsGrace = 10f;
	private Vector3 _velocity;
	private float _smoothYaw;
	private float _smoothYawVel;
	private Vector3 _groundAngles;       // x = pitch, z = roll (degrees)
	private Vector3 _smoothTilt;         // x = pitch, z = roll (degrees)
	private Vector3 _smoothTiltVel;
	private float _banking;
	private float _throttle;
	private float _throttleSide;
	private readonly float[] _hoverOffsetPrev = [-1000f, -1000f, -1000f, -1000f];
	private bool _isOnGround = true;
	private bool _wasOnGround = true;
	private float _groundDist = HoverHeightParked;
	private Vector3 _groundNormal = Vector3.Up;

	// Boost, Jump, Glide, Airbrake & Look-Ahead state
	private float _usedBoostTime;
	private float _boostOldUsedTime;
	private bool _isBoosting;
	private bool _boostEffectStarted;
	private float _lastBoostTime = -100f;
	private float _lastBoostCollisionTime = -100f;
	private float _lastJumpTime = -100f;
	private float _lastJumpPadTime = -100f;
	private bool _inputHeldPostJump;
	private bool _isGliding;
	private float _glideDuration;
	private float _lastGlideStartTime = -100f;
	private float _lastGlideEndTime = -100f;
	private bool _wasAirBraking;
	private bool _brakingEffectsActive;
	private Vector3 _lookAheadAccel;
	private int _simTickCounter;
	private float _driverActivationTime = -100f;

	// Camera state (1:1 with HoverVehicle_DriverCameraOffsetUpdate / FOV_Update / ViewPunch)
	private TimeSince _sinceToggle = 1f;
	private float _camYaw;
	private float _camPitch = 10f;
	private bool _inFreelook;
	private bool _resettingFromFreelook;
	private float _camOffsetUp;
	private float _camFovSmoothed = 70f;
	private float _camDistSmoothed = 200f;
	private float _viewPunchPitch;
	private float _viewPunchPitchVel;
	private bool _camInitialized;

	// Animation state
	private string _currentAnim;
	private AnimationPlayer _animPlayer;
	private bool _vfxBuilt;

	int ICameraModifier.CameraOrder => 150;

	/// <summary>Current world velocity of this Trident (readable by Jump Pads, Gravity Cannons, and Portals).</summary>
	public Vector3 VehicleVelocity => _velocity;

	/// <summary>Normalized remaining boost fuel [0..1].</summary>
	public float BoostFraction => Math.Clamp( 1f - (_usedBoostTime / BoostDuration), 0f, 1f );

	/// <summary>True while the Trident's afterburner boost is active.</summary>
	public bool IsBoosting => _isBoosting;

	/// <summary>True while the Trident is mid-air hover-gliding.</summary>
	public bool IsGliding => _isGliding;

	private PlayerController Driver => _driverSeat.IsValid() ? _driverSeat.GetOccupant() : null;

	/// <summary>True while a player is currently driving or riding in this Trident.</summary>
	public bool HasOccupants =>
		(_driverSeat.IsValid() && _driverSeat.IsOccupied)
		|| (_leftPassengerSeat.IsValid() && _leftPassengerSeat.IsOccupied)
		|| (_rightPassengerSeat.IsValid() && _rightPassengerSeat.IsOccupied);

	public bool IsOccupant( PlayerController player )
	{
		if ( !player.IsValid() ) return false;
		if ( _driverSeat.IsValid() && _driverSeat.GetOccupant() == player ) return true;
		if ( _leftPassengerSeat.IsValid() && _leftPassengerSeat.GetOccupant() == player ) return true;
		if ( _rightPassengerSeat.IsValid() && _rightPassengerSeat.GetOccupant() == player ) return true;
		return false;
	}

	/// <summary>Launches the Trident cleanly off a Jump Pad or Gravity Cannon.</summary>
	public void Launch( Vector3 velocity, bool playPadFx = false )
	{
		_velocity = velocity;
		_isOnGround = false;
		_lastJumpPadTime = Time.Now;
		WorldPosition += Vector3.Up * 18f;
		if ( playPadFx )
		{
			SpawnOneShotVfx( "P_launchpad_launch_vehicle", WorldPosition, WorldRotation );
			ApexMilesPlayer.PlayAt( "JumpPad_LaunchVehicle_3p", WorldPosition, 1.0f );
		}
		PlayVehicleAnim( "hovercraft_chase_idle", "hovercraft_hover_idle" );
	}

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		var startAng = WorldRotation.Angles();
		_smoothYaw = startAng.yaw;
		_camYaw = _smoothYaw;
		_camPitch = 10f;

		// Ensure the Trident ALWAYS has a valid hovercraft model even if spawned outside Olympus
		// or if one of the two Apex Trident RMDL variants isn't present in the local RPaks.
		if ( _renderer.IsValid() && (_renderer.Model is null || !_renderer.Model.IsValid || _renderer.Model.IsError) )
		{
			var mdl = Model.Load( "mount://r5/mdl/vehicle/olympus_hovercraft/olympus_hovercraft_trident.rmdl.vmdl" );
			if ( mdl is not { IsValid: true, IsError: false } )
				mdl = Model.Load( "mount://r5/mdl/vehicle/olympus_hovercraft/olympus_hovercraft_v2.rmdl.vmdl" );
			if ( mdl is { IsValid: true, IsError: false } )
			{
				_renderer.Model = mdl;
				_renderer.Enabled = true;
			}
		}

		// Ensure a clean solid hull collider so E-prompt raycasts and player collisions always hit reliably.
		if ( GetComponent<BoxCollider>() is null )
		{
			var col = AddComponent<BoxCollider>();
			col.Center = new Vector3( 12f, 0f, 32f );
			col.Scale = new Vector3( 196f, 122f, 54f );
		}

		// Keep Rigidbody motion enabled (with Gravity=false) so Sandbox Physgun & HL2 Gravity Gun can pick up and punt the Trident!
		_rb = Components.GetOrCreate<Rigidbody>();
		_rb.MotionEnabled = true;
		_rb.Gravity = false;
		_rb.MassOverride = 180f;
		_rb.LinearDamping = 1.5f;
		_rb.AngularDamping = 3.0f;
		GameObject.Tags.Add( "enable_on_physcannon" );
		_lastSimPos = WorldPosition;
		_hasSimPos = true;

		BuildSeats();

		var lightGo = new GameObject( GameObject, true, "trident_thruster_light" );
		lightGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		lightGo.LocalPosition = new Vector3( -106f, 0f, 44f );
		_thrusterLight = lightGo.AddComponent<PointLight>();
		_thrusterLight.LightColor = new Color( 0.91f, 0.53f, 0.38f ) * 0.5f;
		_thrusterLight.Radius = 220f;
		_thrusterLight.Shadows = false;
		_thrusterLight.Enabled = false;

		PlayVehicleAnim( "hovercraft_grounded_idle", "hovercraft_hover_idle" );
	}

	private void BuildSeats()
	{
		var exitLeft = new GameObject( GameObject, true, "trident_exit_left" )
		{
			LocalPosition = new Vector3( 10f, 108f, 24f )
		};
		exitLeft.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var exitRight = new GameObject( GameObject, true, "trident_exit_right" )
		{
			LocalPosition = new Vector3( 10f, -108f, 24f )
		};
		exitRight.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var exitTop = new GameObject( GameObject, true, "trident_exit_top" )
		{
			LocalPosition = new Vector3( 0f, 0f, 112f )
		};
		exitTop.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		GameObject[] exits = [exitLeft, exitRight, exitTop];

		// Real Trident attachments: 'driver' (0, 0, 46.95), 'passenger0' (60.17, -43.29, 16.51), 'passenger1' (60.17, 43.29, 16.51).
		_driverSeat = CreateSeat( "trident_seat_driver", new Vector3( -4f, 0f, 26f ), Rotation.Identity,
			allowWeapons: false, pose: BaseChair.AnimatorSitPose.ChairForward, sitHeight: 0f,
			title: "Drive Trident Hovercraft", exits: exits );

		_leftPassengerSeat = CreateSeat( "trident_seat_left", new Vector3( 52f, 44f, 16f ), Rotation.FromYaw( 35f ),
			allowWeapons: true, pose: BaseChair.AnimatorSitPose.Chair, sitHeight: 0f,
			title: "Ride Trident Left Seat", exits: [exitLeft, exitTop, exitRight] );

		_rightPassengerSeat = CreateSeat( "trident_seat_right", new Vector3( 52f, -44f, 16f ), Rotation.FromYaw( -35f ),
			allowWeapons: true, pose: BaseChair.AnimatorSitPose.Chair, sitHeight: 0f,
			title: "Ride Trident Right Seat", exits: [exitRight, exitTop, exitLeft] );
	}

	private BaseChair CreateSeat( string name, Vector3 localPos, Rotation localRot, bool allowWeapons,
		BaseChair.AnimatorSitPose pose, float sitHeight, string title, GameObject[] exits )
	{
		var go = new GameObject( GameObject, true, name )
		{
			LocalPosition = localPos,
			LocalRotation = localRot
		};
		go.Flags |= GameObjectFlags.NotSaved;

		var eyeGo = new GameObject( go, true, $"{name}_eye" )
		{
			LocalPosition = new Vector3( 4f, 0f, 38f )
		};
		eyeGo.Flags |= GameObjectFlags.NotSaved;

		var chair = go.AddComponent<BaseChair>();
		chair.SeatPosition = go;
		chair.EyePosition = eyeGo;
		chair.AllowWeapons = allowWeapons;
		chair.SitPose = pose;
		chair.SitHeight = sitHeight;
		chair.PitchRange = new Vector2( -40f, 65f );
		chair.YawRange = allowWeapons ? new Vector2( -150f, 150f ) : new Vector2( -115f, 115f );
		chair.ExitPoints = exits;
		chair.TooltipTitle = title;
		chair.TooltipIcon = "directions_car";
		return chair;
	}

	bool IPressable.CanPress( IPressable.Event e )
	{
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() || IsOccupant( player ) ) return false;
		return _sinceToggle > 0.35f && FindOpenSeat() is not null;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new( _driverSeat.IsValid() && !_driverSeat.IsOccupied ? "Drive Trident Hovercraft [E]" : "Ride Trident Passenger Seat [E]", "directions_car", null );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		return player.IsValid() && TryEnter( player );
	}

	private BaseChair FindOpenSeat()
	{
		if ( _driverSeat.IsValid() && !_driverSeat.IsOccupied ) return _driverSeat;
		if ( _leftPassengerSeat.IsValid() && !_leftPassengerSeat.IsOccupied ) return _leftPassengerSeat;
		if ( _rightPassengerSeat.IsValid() && !_rightPassengerSeat.IsOccupied ) return _rightPassengerSeat;
		return null;
	}

	private bool TryEnter( PlayerController player )
	{
		if ( _sinceToggle <= 0.35f || !player.IsValid() || IsOccupant( player ) ) return false;
		var seat = FindOpenSeat();
		if ( seat is null ) return false;

		_sinceToggle = 0;
		seat.Sit( player );
		return true;
	}

	private void OnDriverEntered( PlayerController driver )
	{
		_activeDriver = driver;
		_sinceToggle = 0;
		_driverActivationTime = Time.Now;
		_camInitialized = false;
		_camYaw = _smoothYaw;
		_camPitch = 10f;
		_inFreelook = false;
		_resettingFromFreelook = false;
		_camOffsetUp = 0f;
		_viewPunchPitch = 0f;
		_viewPunchPitchVel = 0f;

		// Disable dynamic Rigidbody motion while actively driven so Rubikon never fights StepHoverMove!
		if ( _rb.IsValid() )
		{
			_rb.Velocity = Vector3.Zero;
			_rb.AngularVelocity = Vector3.Zero;
			_rb.MotionEnabled = false;
		}

		// Pause MoveModeWalk while seated (BaseChair disables driver.Body, which can otherwise trigger MoveModeWalk PrePhysicsStep NREs).
		_pausedWalkModes = [];
		foreach ( var wm in driver.Components.GetAll<Sandbox.Movement.MoveModeWalk>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( wm.IsValid() && wm.Enabled )
			{
				wm.Enabled = false;
				_pausedWalkModes.Add( wm );
			}
		}

		// Force Third Person so the driver sits visibly in the cockpit and first-person weapons NEVER render!
		_savedThirdPerson = driver.ThirdPerson;
		driver.ThirdPerson = true;

		_savedWeapon = null;
		if ( driver.Components.GetInAncestorsOrSelf<BaseInventoryComponent>() is { IsValid: true } inv )
		{
			if ( inv.ActiveItem.IsValid() )
			{
				_savedWeapon = inv.ActiveItem;
				inv.ForceHolster();
			}
		}

		EnsureThrusterVfx();
		SetGroupActive( _idleEngineVfx, true );
		SetBoostVfx( false );
		PlayVehicleAnim( "hovercraft_hover_idle", "hovercraft_activate_hover" );
		_engineSounds = ApexMilesPlayer.Play( "HoverVehicle_Engine_Loop_3P", GameObject, world: true, volume: 0.48f, loop: true );
		ApexMilesPlayer.PlayAt( "HoverVehicle_Engine_Start", WorldPosition, 0.85f );
	}

	private void OnDriverExited( PlayerController previousDriver )
	{
		_activeDriver = null;
		_sinceToggle = 0;
		_camInitialized = false;
		_isBoosting = false;
		_boostEffectStarted = false;
		_isGliding = false;
		_glideDuration = 0f;
		_inFreelook = false;

		if ( _pausedWalkModes is not null )
		{
			foreach ( var wm in _pausedWalkModes )
				if ( wm.IsValid() ) wm.Enabled = true;
			_pausedWalkModes = null;
		}

		// Restore dynamic Rigidbody motion when parked so Physgun & Gravity Gun can pick up and move the Trident.
		if ( _rb.IsValid() )
		{
			_rb.MotionEnabled = true;
			_rb.Velocity = Vector3.Zero;
			_rb.AngularVelocity = Vector3.Zero;
		}

		if ( previousDriver.IsValid() )
		{
			previousDriver.ThirdPerson = _savedThirdPerson;
			if ( _savedWeapon.IsValid() && previousDriver.Components.GetInAncestorsOrSelf<BaseInventoryComponent>() is { IsValid: true } inv
				&& !inv.ActiveItem.IsValid() )
			{
				inv.Switch( _savedWeapon );
			}
			if ( previousDriver.Body.IsValid() )
				previousDriver.Body.Velocity = _velocity * 0.35f + Vector3.Up * 110f;
		}
		_savedWeapon = null;

		SetBoostVfx( false );
		StopAllDriveVfx();
		StopEngineAudio();
		PlayVehicleAnim( "hovercraft_grounded_idle", "hovercraft_hover_idle" );
		ApexMilesPlayer.PlayAt( "HoverVehicle_Engine_Stop", WorldPosition, 0.85f );
	}

	private void EjectAll()
	{
		if ( _driverSeat.IsValid() && _driverSeat.GetOccupant() is { IsValid: true } d )
			_driverSeat.Eject( d );
		if ( _leftPassengerSeat.IsValid() && _leftPassengerSeat.GetOccupant() is { IsValid: true } l )
			_leftPassengerSeat.Eject( l );
		if ( _rightPassengerSeat.IsValid() && _rightPassengerSeat.GetOccupant() is { IsValid: true } r )
			_rightPassengerSeat.Eject( r );

		if ( _activeDriver.IsValid() )
			OnDriverExited( _activeDriver );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		ApexEffects.SpawnImpact( Scene, damage.Position == Vector3.Zero ? WorldPosition + Vector3.Up * 24f : damage.Position, Vector3.Up, ApexAmmoTheme.Energy );
		var occupants = new List<PlayerController>( 3 );
		if ( _driverSeat.IsValid() && _driverSeat.GetOccupant() is { IsValid: true } d ) occupants.Add( d );
		if ( _leftPassengerSeat.IsValid() && _leftPassengerSeat.GetOccupant() is { IsValid: true } l ) occupants.Add( l );
		if ( _rightPassengerSeat.IsValid() && _rightPassengerSeat.GetOccupant() is { IsValid: true } r ) occupants.Add( r );
		if ( occupants.Count == 0 ) return;

		var share = damage.Damage / MathF.Max( 1, occupants.Count );
		foreach ( var occ in occupants )
		{
			if ( occ.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } target )
				target.OnDamage( new DamageInfo( share, damage.Attacker, damage.Weapon ) { Position = occ.WorldPosition } );
		}
	}

	/// <summary>
	/// 1:1 port of <c>HoverVehicle_DriverCameraOffsetUpdate</c>, <c>HoverVehicle_DriverCameraOffset</c>,
	/// <c>HoverVehicle_FOV_Update</c>, <c>GetCameraDistForScaledFov</c>, and <c>HoverVehicle_CalcCamShake</c>.
	/// </summary>
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( Scene.Camera != camera )
			return;

		var driver = Driver;
		if ( !driver.IsValid() || driver.IsProxy )
		{
			_camInitialized = false;
			return;
		}

		if ( !driver.ThirdPerson )
			driver.ThirdPerson = true;

		var dt = MathF.Max( MathF.Min( Time.Delta, 0.05f ), 1e-4f );
		var baseFov = Math.Clamp( view.FieldOfView, 60f, 110f );
		if ( !_camInitialized )
		{
			_camInitialized = true;
			_camYaw = _smoothYaw;
			_camPitch = 10f;
			_camOffsetUp = 0f;
			_camFovSmoothed = baseFov;
			_camDistSmoothed = GetCameraDistForScaledFov( baseFov );
		}

		// Mouse look directly drives playerViewAngles (steering the Trident unless holding RMB for Freelook!)
		var look = Input.AnalogLook;
		if ( MathF.Abs( look.yaw ) > 1e-4f || MathF.Abs( look.pitch ) > 1e-4f )
		{
			_camYaw = Angles.NormalizeAngle( _camYaw + look.yaw );
			_camPitch = Math.Clamp( _camPitch + look.pitch, ViewClampMinPitch, ViewClampMaxPitch );
			if ( !_inFreelook )
				_resettingFromFreelook = false;
		}

		// Freelook (hold RMB / attack2): freezes vehicle yaw while you look around; releasing springs camera back to hull yaw!
		var wantFreelook = Input.Down( "attack2" );
		if ( !wantFreelook && _inFreelook )
			_resettingFromFreelook = true;
		_inFreelook = wantFreelook;

		if ( _resettingFromFreelook && !_inFreelook )
		{
			var diff = Angles.NormalizeAngle( _smoothYaw - _camYaw );
			if ( MathF.Abs( diff ) < 0.5f )
			{
				_camYaw = _smoothYaw;
				_resettingFromFreelook = false;
			}
			else
			{
				var alpha = 1f - MathF.Exp( -FreelookResetRate * dt );
				_camYaw = Angles.NormalizeAngle( _camYaw + diff * alpha );
			}
		}

		// HoverVehicle_DriverCameraOffsetUpdate: speed-based height rise smoothed at exp(-4 * dt)
		var speed3D = _velocity.Length;
		var targetOffsetUp = RemapClamped( speed3D, 0f, MaxSpeedForward, 0f, CamOffsetHeightSpeedDelta );
		var camExp = MathF.Exp( -CamSmoothRate * dt );
		_camOffsetUp = (1f - camExp) * targetOffsetUp + camExp * _camOffsetUp;

		// HoverVehicle_FOV_Update: keep idle at player's normal baseFov (never zoom in on entry!),
		// ramping cleanly +14 deg at cruise (800 u/s) and +26 deg during afterburner boost (1200 u/s)!
		var horizSpeed = _velocity.WithZ( 0 ).Length;
		var visualBoostMaxSpeed = MaxSpeedForward * SpeedBoostVisualMaxScale; // 1200 u/s
		var cruiseFov = MathF.Min( baseFov + 14.0f, 110.0f );
		var boostFov = MathF.Min( baseFov + 26.0f, 115.0f );
		var targetFov = horizSpeed <= MaxSpeedForward
			? RemapClamped( horizSpeed, 0f, MaxSpeedForward, baseFov, cruiseFov )
			: RemapClamped( horizSpeed, MaxSpeedForward, visualBoostMaxSpeed, cruiseFov, boostFov );
		var fovAlpha = 1f - MathF.Exp( -8.0f * dt );
		_camFovSmoothed = MathX.Lerp( _camFovSmoothed, targetFov, fovAlpha );

		var boostVisualFrac = horizSpeed > MaxSpeedForward
			? RemapClamped( horizSpeed, MaxSpeedForward, visualBoostMaxSpeed, 0f, 1f )
			: 0f;
		var targetDist = GetCameraDistForScaledFov( _camFovSmoothed ) + SmoothCurve( boostVisualFrac ) * CamDistExtraForBoost;
		_camDistSmoothed = MathX.Lerp( _camDistSmoothed, targetDist, fovAlpha );

		// Critically damped recovery for Boost (-6 deg) / Airbrake (+3 deg) viewpunch
		SmoothCD( ref _viewPunchPitch, ref _viewPunchPitchVel, 0f, 0.28f, dt );

		// HoverVehicle_CalcCamShake: subtle high-frequency pitch/roll rumble scaled by speed & boost
		float shakeIntensity = horizSpeed <= MaxSpeedForward
			? RemapClamped( horizSpeed, 0f, MaxSpeedForward, 0.0f, 0.45f )
			: RemapClamped( horizSpeed, MaxSpeedForward, visualBoostMaxSpeed, 0.45f, 1.35f );
		shakeIntensity = SmoothCurve( Math.Clamp( shakeIntensity * 0.65f, 0f, 1f ) );
		var shakeWave = MathF.Sin( Time.Now * 52f );
		var shakePitch = shakeWave * shakeIntensity * 0.10f;
		var shakeRoll = MathF.Cos( Time.Now * 43f ) * shakeIntensity * 0.20f;

		// Drive the seated driver's head/eye look direction cleanly
		var relYaw = Angles.NormalizeAngle( _camYaw - _smoothYaw );
		driver.EyeAngles = new Angles( Math.Clamp( _camPitch, -30f, 45f ), Math.Clamp( relYaw, -110f, 110f ), 0f );

		// C_BaseAnimating::GetThirdPersonViewPosition + HoverVehicle_DriverCameraOffset
		var vehUp = WorldRotation.Up;
		var pivot = WorldPosition + Vector3.Up * 44f + vehUp * (CamOffsetHeightBase + _camOffsetUp);
		var camAngles = new Angles(
			Math.Clamp( _camPitch + _viewPunchPitch + shakePitch, -35f, 55f ),
			_camYaw,
			shakeRoll );
		var camRot = Rotation.From( camAngles );
		var desiredPos = pivot - camRot.Forward * _camDistSmoothed;

		var tr = Scene.Trace.Sphere( 8f, pivot, desiredPos )
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( driver.GameObject )
			.WithoutTags( "trigger", "player" )
			.Run();

		view.Position = tr.Hit ? tr.EndPosition + tr.Normal * 4f : desiredPos;
		view.Rotation = camRot;
		view.FieldOfView = _camFovSmoothed;
	}

	protected override void OnUpdate()
	{
		if ( !_renderer.IsValid() )
			_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();

		var dt = MathF.Min( Time.Delta, 0.05f );
		if ( dt <= 1e-5f ) return;

		// Track driver seat transitions cleanly
		var currentDriver = Driver;
		if ( currentDriver != _activeDriver )
		{
			if ( _activeDriver.IsValid() )
				OnDriverExited( _activeDriver );
			if ( currentDriver.IsValid() )
				OnDriverEntered( currentDriver );
		}

		// Keep weapon holstered while driving
		if ( currentDriver.IsValid() && !currentDriver.IsProxy )
		{
			if ( currentDriver.Components.GetInAncestorsOrSelf<BaseInventoryComponent>() is { IsValid: true } inv && inv.ActiveItem.IsValid() )
				inv.ForceHolster();
		}

		// Yield cleanly to Physgun / Gravity Gun whenever a player grabs, carries, freezes, or punts the Trident!
		var heldExternally = false;
		if ( !currentDriver.IsValid() && _rb.IsValid() )
		{
			if ( !_rb.MotionEnabled )
			{
				// Frozen in midair with Physgun right-click — respect frozen pose cleanly!
				_velocity = Vector3.Zero;
				_smoothYaw = WorldRotation.Yaw();
				_lastSimPos = WorldPosition;
				UpdateVehicleAnimations( null );
				return;
			}
			if ( _hasSimPos && (_rb.Velocity.Length > 35f || WorldPosition.Distance( _lastSimPos ) > 4f) )
			{
				heldExternally = true;
				_externalPhysicsGrace = 0;
			}
		}

		if ( heldExternally || (!currentDriver.IsValid() && _externalPhysicsGrace < 0.25f && _rb.IsValid() && _rb.Velocity.Length > 60f) )
		{
			if ( _rb.IsValid() )
				_velocity = _rb.Velocity;
			_smoothYaw = WorldRotation.Yaw();
			_lastSimPos = WorldPosition;
			_hasSimPos = true;
			UpdateVehicleAnimations( null );
			return;
		}

		StepHoverMove( dt, currentDriver );
		if ( _rb.IsValid() && _rb.MotionEnabled )
		{
			_rb.Velocity = Vector3.Zero;
			_rb.AngularVelocity = Vector3.Zero;
		}
		_lastSimPos = WorldPosition;
		_hasSimPos = true;
		UpdateVehicleAnimations( currentDriver );
	}

	/// <summary>
	/// Core Trident hovercraft movement, suspension, steering, boost, jump, and glide step.
	/// </summary>
	private void StepHoverMove( float dt, PlayerController driver )
	{
		var hasDriver = driver.IsValid() && !driver.IsProxy;
		var now = Time.Now;
		_simTickCounter++;

		// ---- 0. Gather driver inputs ----
		float rawFwd = 0f;
		float rawSide = 0f; // +1 = right, -1 = left (matching Source cmd->sidemove)
		bool airBraking = false;
		bool airBrakePressed = false;
		bool wantBoost = false;
		bool jumpDown = false;
		bool jumpPressed = false;

		if ( hasDriver )
		{
			rawFwd = (Input.Down( "forward" ) ? 1f : 0f) - (Input.Down( "backward" ) ? 1f : 0f);
			rawSide = (Input.Down( "right" ) ? 1f : 0f) - (Input.Down( "left" ) ? 1f : 0f);
			airBraking = Input.Down( "duck" );
			airBrakePressed = airBraking && !_wasAirBraking;
			_wasAirBraking = airBraking;

			wantBoost = !airBraking
				&& (now - _driverActivationTime) >= 0.1f
				&& (Input.Down( "run" ) || Input.Down( "attack1" ));
			jumpDown = Input.Down( "jump" );
			jumpPressed = Input.Pressed( "jump" );
		}
		else
		{
			_wasAirBraking = false;
		}

		// ---- 1. HoverVehicle_TraceGround (center ground trace) ----
		TraceGroundCenter();

		// ---- 2. HoverVehicle_CalcRotation (camera-steered yaw with SmoothCD) ----
		var prevYaw = _smoothYaw;
		if ( hasDriver && !_inFreelook )
		{
			var targetYaw = _camYaw;
			var deltaYaw = Angles.NormalizeAngle( _smoothYaw - targetYaw );
			if ( MathF.Abs( deltaYaw ) < 0.1f && MathF.Abs( _smoothYawVel ) < 0.2f )
			{
				_smoothYaw = targetYaw;
				_smoothYawVel = 0f;
			}
			else
			{
				var smoothTime = _isBoosting ? YawSmoothTimeBoosting : YawSmoothTimeNormal;
				var delta = deltaYaw;
				SmoothCD( ref delta, ref _smoothYawVel, 0f, smoothTime, dt );
				_smoothYaw = Angles.NormalizeAngle( targetYaw + delta );
			}
		}
		else
		{
			_smoothYawVel = 0f;
		}

		// ---- 3. HoverVehicle_ApplyGravityAndHoverAcceleration (4-wheel diamond suspension) ----
		ApplyGravityAndHoverSuspension( dt, hasDriver );

		// ---- 4. Ground-aligned basis + HoverVehicle_SideDrag ----
		var groundRot = Rotation.From( new Angles( _groundAngles.x, prevYaw, _groundAngles.z ) );
		var groundFwd = groundRot.Forward;
		var groundLeft = groundRot.Left; // +Y in s&box!

		if ( SideDrag > 0f )
		{
			var sideSpeed = Vector3.Dot( _velocity, groundLeft );
			_velocity -= groundLeft * (sideSpeed * SideDrag * dt);
		}

		// ---- 5. HoverVehicle_CalcWishDirection + HoverVehicle_SteerVelocity ----
		CalcWishDirection( rawFwd, rawSide, wantBoost && (_usedBoostTime < BoostDuration), airBraking, out float fwdMove, out float leftMove );
		var velBeforeSteer = _velocity;
		_velocity = SteerVelocity( fwdMove, leftMove, airBraking, groundFwd, groundLeft, dt );

		// ---- 6. Acceleration-driven Tilt & Banking + HoverVehicle_UpdateTilt ----
		var accelWorld = (_velocity - velBeforeSteer) / dt;
		var modelYawRot = Rotation.FromYaw( _smoothYaw );
		var accelFwd = Vector3.Dot( accelWorld, modelYawRot.Forward );
		var accelLeft = Vector3.Dot( accelWorld, modelYawRot.Left );

		var tiltPitchGoal = accelFwd * TiltFromAccelFwd;
		var tiltRollFromAccel = -accelLeft * TiltFromAccelSide;
		var bankingGoal = Math.Clamp( tiltRollFromAccel / (TiltMaxDeg * BankingScale), -1f, 1f );
		var bankExp = MathF.Exp( (-2.0f / TiltSmoothTime) * dt );
		_banking = (1f - bankExp) * bankingGoal + bankExp * _banking;

		UpdateTilt( new Vector3( tiltPitchGoal, 0f, tiltRollFromAccel ), dt );

		// ---- 7. Airbrake ViewPunch & Audio ----
		if ( airBrakePressed )
		{
			var hSpd = _velocity.WithZ( 0 ).Length;
			if ( hSpd > 500f )
				AddViewPunch( ViewPunchBrakePitch );
			if ( hSpd > 250f )
				ApexMilesPlayer.PlayAt( "HoverVehicle_Engine_Stop", WorldPosition, 0.55f );
		}

		// ---- 8. Spacebar Hover-Jump ----
		bool jumpedThisTick = false;
		var sinceJump = MathF.Max( 0f, now - _lastJumpTime );
		if ( hasDriver && jumpPressed && sinceJump > JumpDebounce && _isOnGround )
		{
			_velocity.z += JumpSpeed;
			_lastJumpTime = now;
			_isOnGround = false;
			jumpedThisTick = true;
			StartJumpJetVfx();
			ApexMilesPlayer.PlayAt( "Hoverboard_Boost_DoubleJump_3p", WorldPosition, 0.9f );
		}

		// ---- 9. Reworked Trident Type 3 Mid-Air Hover-Glide (hold Space while airborne) ----
		if ( jumpedThisTick )
			_inputHeldPostJump = true;
		else if ( _inputHeldPostJump && !jumpDown )
			_inputHeldPostJump = false;

		var sinceGlideEnd = now - _lastGlideEndTime;
		bool canGlide = hasDriver
			&& !_isOnGround
			&& jumpDown
			&& sinceGlideEnd >= GlideDebounce
			&& sinceJump >= GlidePostJumpDelay
			&& (!_inputHeldPostJump || _isGliding)
			&& (!_isGliding || _glideDuration <= GlideMaxDuration);

		if ( canGlide )
		{
			if ( !_isGliding )
			{
				_isGliding = true;
				_lastGlideStartTime = now;
				_inputHeldPostJump = true;
			}

			_glideDuration += dt;
			var glideElapsed = now - _lastGlideStartTime;
			var t = Math.Clamp( glideElapsed / GlideToMinThrustDuration, 0f, 1f );
			var upThrust = MathX.Lerp( GlideMaxThrust, GlideMinThrust, t ) * SvGravity;
			var vz = _velocity.z + upThrust * dt;
			var tightness = vz > 0f ? GlideTightnessUp : GlideTightnessDown;
			_velocity.z = vz * MathF.Exp( (-0.69314718f / tightness) * dt );
		}
		else if ( _isGliding )
		{
			_isGliding = false;
			_lastGlideEndTime = now;
			_glideDuration = 0f;
		}

		// ---- 10. Hold-to-Boost ----
		_isBoosting = false;
		var sinceLastBoost = MathF.Max( 0f, now - _lastBoostTime );
		var sinceBoostCollision = now - _lastBoostCollisionTime;

		if ( hasDriver && (BoostDuration - _usedBoostTime) > 0f && sinceBoostCollision > BoostCollisionDelay && wantBoost )
		{
			_isBoosting = true;
			if ( !_boostEffectStarted )
			{
				_boostOldUsedTime = _usedBoostTime;
				_boostEffectStarted = true;
				if ( (now - _lastBoostTime) > 0.25f )
					AddViewPunch( ViewPunchBoostPitch );
				SetBoostVfx( true );
				ApexMilesPlayer.PlayAt( "HoverVehicle_Boost", WorldPosition, 0.95f );
			}

			_usedBoostTime = MathF.Min( BoostDuration, _usedBoostTime + dt );
			_lastBoostTime = now;

			// hover_vehicle_boost_direction_style = 2 (camera heading), freelook = 0 (vehicle heading)
			var boostYaw = _inFreelook ? _smoothYaw : _camYaw;
			var boostDir = Rotation.FromYaw( boostYaw ).Forward.WithZ( 0 ).Normal;

			var oldZ = _velocity.z;
			var along = Vector3.Dot( _velocity, boostDir );
			var boostMag = MathF.Max( along + BoostMinSpeed, BoostMinSpeed ) - along;

			// Pitch decay when nose is pitched steeply upward/downward beyond tolerance
			float pitchDecay = 1f;
			if ( MathF.Abs( _smoothTilt.x ) > BoostPitchTolerance )
			{
				var pitchFrac = Math.Clamp( _smoothTilt.x / -90.0f, 0f, 1f );
				pitchDecay = Math.Clamp( MathF.Exp( (-0.69314718f / BoostPitchDecayHalfLife) * pitchFrac ), 0f, 1f );
			}

			var cappedSpeed = MathF.Min( boostMag, BoostMaxSpeed ) * pitchDecay;
			var boostElapsed = MathF.Min( _usedBoostTime - _boostOldUsedTime, BoostDelayFullSpeed );
			var ramp = 0.8f + 0.2f * Math.Clamp( boostElapsed / BoostDelayFullSpeed, 0f, 1f );

			var horizBoost = boostDir * (cappedSpeed * ramp);
			_velocity.x = horizBoost.x;
			_velocity.y = horizBoost.y;

			// Preserve vertical velocity (clamped to ±600 u/s except right after a Jump Pad launch)
			_velocity.z = (now - _lastJumpPadTime) <= BoostVertJumpPadDelay
				? oldZ
				: Math.Clamp( oldZ, -BoostMaxVertSpeed, BoostMaxVertSpeed );
		}
		else
		{
			if ( _boostEffectStarted )
			{
				_boostEffectStarted = false;
				SetBoostVfx( false );
			}

			// Rework: partial recharge after BoostPartialCooldown (5s) at 0.5 s/s
			if ( _usedBoostTime > 0f && sinceLastBoost >= BoostPartialCooldown )
			{
				_usedBoostTime = MathF.Max( 0f, _usedBoostTime - BoostRegenRate * dt );
			}
		}

		// ---- 11. Look-Ahead Slope/Ramp Climber (every 7th tick + apply every tick) ----
		if ( _simTickCounter % 7 == 0 )
			UpdateLookAhead( groundRot );
		ApplyLookAheadAcceleration( dt );

		// ---- 12. Swept Hull Movement with Step-Up & Multi-Plane Frictionless Slide ----
		MoveAndSlide( dt );

		// ---- 13. Update Grounded Transition & Landing SFX (matches C_PlayerVehicle::ClientThink) ----
		var hoverH = GetHoverHeight( hasDriver );
		var anyWheelEngaged = false;
		for ( int i = 0; i < 4; i++ )
		{
			if ( _hoverOffsetPrev[i] < hoverH )
			{
				anyWheelEngaged = true;
				break;
			}
		}
		_isOnGround = anyWheelEngaged;
		if ( hasDriver && !_wasOnGround && _isOnGround )
			ApexMilesPlayer.PlayAt( "HoverVehicle_Landing", WorldPosition, 0.8f );
		_wasOnGround = _isOnGround;

		// Update authentic Trident movement/CP1/braking/jump VFX (HoverVehicle_MovementEffectsUpdate)
		UpdateMovementVfx( hasDriver, now );

		// Update thruster glow light (matches real Apex colors: warm amber-orange cruise, electric blue boost/jump)
		if ( _thrusterLight.IsValid() )
		{
			_thrusterLight.Enabled = hasDriver;
			if ( hasDriver )
			{
				_thrusterLight.LightColor = _isBoosting || _activeJumpVfx.IsValid()
					? new Color( 0.37f, 0.58f, 1.0f ) * 3.8f
					: new Color( 0.91f, 0.53f, 0.38f ) * (0.6f + MathF.Max( 0f, _throttle ) * 1.4f);
			}
		}
	}

	private float GetHoverHeight( bool hasDriver ) => hasDriver ? HoverHeightDriving : HoverHeightParked;

	private void TraceGroundCenter()
	{
		var start = WorldPosition + Vector3.Up * HullCenterZ;
		var maxTrace = HullCenterZ + LookAheadHeight;
		var tr = Scene.Trace.Ray( start, start + Vector3.Down * maxTrace )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player" )
			.Run();

		if ( tr.Hit )
		{
			_groundDist = MathF.Max( 0f, WorldPosition.z - tr.EndPosition.z );
			_groundNormal = tr.Normal;
		}
		else
		{
			_groundDist = LookAheadHeight;
			_groundNormal = Vector3.Up;
		}
	}

	/// <summary>
	/// 1:1 port of <c>HoverVehicle_ApplyGravityAndHoverAcceleration</c>:
	/// 4-point diamond (<c>s_hoverWheelDirs</c>: front, rear, left, right) sphere-swept hover suspension
	/// + exact crest/valley ground angle calculation.
	/// </summary>
	private void ApplyGravityAndHoverSuspension( float dt, bool hasDriver )
	{
		var gravity = SvGravity * HoverGravityScale;
		var hoverH = GetHoverHeight( hasDriver );
		var radius = SuspensionRadius;
		var halfLen = MathF.Max( 1f, HullHalfLength - WheelOffset - radius );
		var halfWidth = MathF.Max( 1f, HullHalfWidth - WheelOffset - radius );

		var traceLen = HullCenterZ + LookAheadHeight;
		var targetDist = HullCenterZ + hoverH;

		// Exact s_hoverWheelDirs order: [0] Front (+X), [1] Rear (-X), [2] Left (+Y), [3] Right (-Y)
		ReadOnlySpan<Vector3> wheelLocalOffsets =
		[
			new( halfLen, 0f, HullCenterZ ),
			new( -halfLen, 0f, HullCenterZ ),
			new( 0f, halfWidth, HullCenterZ ),
			new( 0f, -halfWidth, HullCenterZ ),
		];

		Span<float> wheelGroundZ = stackalloc float[4];
		int hitCount = 0;

		for ( int i = 0; i < 4; i++ )
		{
			var start = WorldTransform.PointToWorld( wheelLocalOffsets[i] );
			var end = start + Vector3.Down * traceLen;
			var tr = Scene.Trace.Sphere( radius, start, end )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "player" )
				.Run();

			var offset = (tr.Fraction * traceLen + radius) - targetDist;
			if ( tr.Hit || tr.StartedSolid )
			{
				wheelGroundZ[i] = tr.EndPosition.z;
				hitCount++;
			}
			else
			{
				wheelGroundZ[i] = -65536f;
			}

			if ( offset >= hoverH )
			{
				offset = hoverH;
				_velocity.z -= gravity * dt * 0.25f;
			}
			else
			{
				var prevOffset = _hoverOffsetPrev[i] <= -500f ? offset : _hoverOffsetPrev[i];
				// When parked (hoverH = 10u), cap effective spring stiffness to the driving height (40u) and use
				// critical damping against velocity.z so explicit Euler never oscillates/vibrates at rest.
				var effectiveHoverH = hasDriver ? MathF.Max( 0.1f, hoverH ) : MathF.Max( hoverH, HoverHeightDriving );
				var stiffnessK = (gravity * SuspensionStiffness) / effectiveHoverH;
				var dOffset = hasDriver ? (offset - prevOffset) / dt : _velocity.z;
				var drag = hasDriver ? SuspensionDrag : 2.1f * MathF.Sqrt( stiffnessK );
				var accelZ = MathF.Max( -gravity, -drag * dOffset - stiffnessK * offset );

				// On non-walkable steep slopes (normal.z < 0.7), redirect suspension force along slope normal
				if ( tr.Normal.z < 0.7f && tr.Normal.LengthSquared > 0.01f )
				{
					var n = tr.Normal.Normal;
					var nDot = (accelZ + gravity) * n.z;
					_velocity.x += nDot * n.x * dt * 0.25f;
					_velocity.y += nDot * n.y * dt * 0.25f;
					accelZ = nDot * n.z - gravity;
				}

				_velocity.z += accelZ * dt * 0.25f;
			}

			_hoverOffsetPrev[i] = offset;
		}

		// Parked auto-settle: cleanly lock unoccupied Tridents onto their parked rest height with zero vertical vibration.
		if ( !hasDriver && hitCount == 4 && _velocity.WithZ( 0 ).LengthSquared < 25f && MathF.Abs( _velocity.z ) < 45f )
		{
			var avgOff = (_hoverOffsetPrev[0] + _hoverOffsetPrev[1] + _hoverOffsetPrev[2] + _hoverOffsetPrev[3]) * 0.25f;
			if ( MathF.Abs( avgOff ) < 4.0f )
			{
				_velocity.x *= MathF.Exp( -14f * dt );
				_velocity.y *= MathF.Exp( -14f * dt );
				_velocity.z = 0f;
				if ( MathF.Abs( avgOff ) > 0.05f )
					WorldPosition = WorldPosition.WithZ( WorldPosition.z - avgOff * (1f - MathF.Exp( -10f * dt )) );
			}
		}

		// Crest/valley ground pitch & roll from the 4-wheel diamond
		if ( hitCount == 4 )
		{
			float frontZ = wheelGroundZ[0];
			float rearZ = wheelGroundZ[1];
			float leftZ = wheelGroundZ[2];
			float rightZ = wheelGroundZ[3];
			float avgFB = (frontZ + rearZ) * 0.5f;
			float avgLR = (leftZ + rightZ) * 0.5f;

			float pitchRad;
			float rollRad;

			if ( avgFB > avgLR )
			{
				pitchRad = MathF.Asin( Math.Clamp( (rearZ - frontZ) / (2f * halfLen), -1f, 1f ) );
				var baseRollSin = (leftZ - rightZ) / (2f * halfWidth);
				float blend;
				float halfDelta;
				if ( leftZ <= rightZ )
				{
					blend = MathF.Abs( avgFB - leftZ ) > 1e-4f ? Math.Clamp( (rightZ - leftZ) / (avgFB - leftZ), 0f, 1f ) : (rightZ < avgFB ? 0f : 1f);
					halfDelta = avgFB - rightZ;
				}
				else
				{
					blend = MathF.Abs( avgFB - rightZ ) > 1e-4f ? Math.Clamp( (leftZ - rightZ) / (avgFB - rightZ), 0f, 1f ) : (leftZ < avgFB ? 0f : 1f);
					halfDelta = leftZ - avgFB;
				}
				rollRad = MathF.Asin( Math.Clamp( baseRollSin + ((halfDelta / halfWidth) - baseRollSin) * blend, -1f, 1f ) );
			}
			else
			{
				rollRad = MathF.Asin( Math.Clamp( (leftZ - rightZ) / (2f * halfWidth), -1f, 1f ) );
				var basePitchSin = (rearZ - frontZ) / (2f * halfLen);
				float blend;
				float halfDelta;
				if ( frontZ <= rearZ )
				{
					blend = MathF.Abs( avgLR - frontZ ) > 1e-4f ? Math.Clamp( (rearZ - frontZ) / (avgLR - frontZ), 0f, 1f ) : (rearZ < avgLR ? 0f : 1f);
					halfDelta = rearZ - avgLR;
				}
				else
				{
					blend = MathF.Abs( avgLR - rearZ ) > 1e-4f ? Math.Clamp( (frontZ - rearZ) / (avgLR - rearZ), 0f, 1f ) : (frontZ < avgLR ? 0f : 1f);
					halfDelta = avgLR - frontZ;
				}
				pitchRad = MathF.Asin( Math.Clamp( basePitchSin + ((halfDelta / halfLen) - basePitchSin) * blend, -1f, 1f ) );
			}

			const float Rad2Deg = 57.295776f;
			_groundAngles.x = Math.Clamp( pitchRad * Rad2Deg, -TiltMaxDeg, TiltMaxDeg );
			_groundAngles.z = Math.Clamp( rollRad * Rad2Deg, -TiltMaxDeg, TiltMaxDeg );
		}
		else
		{
			// Airborne or over a ledge edge: relax ground slope angles smoothly back to level
			var decay = MathF.Exp( -3.0f * dt );
			_groundAngles.x *= decay;
			_groundAngles.z *= decay;
		}
	}

	private static void CalcWishDirection( float rawFwd, float rawSide, bool boosting, bool airBraking, out float fwdMove, out float leftMove )
	{
		fwdMove = Math.Clamp( rawFwd, -1f, 1f );
		var side = Math.Clamp( rawSide, -1f, 1f );
		var lenSq = fwdMove * fwdMove + side * side;
		if ( lenSq > 1f )
		{
			var inv = 1f / MathF.Sqrt( lenSq );
			fwdMove *= inv;
			side *= inv;
		}

		if ( boosting )
		{
			lenSq = fwdMove * fwdMove + side * side;
			if ( lenSq < 1e-6f )
			{
				fwdMove = 1f;
				side = 0f;
			}
			else if ( lenSq < 1f )
			{
				var inv = 1f / MathF.Sqrt( lenSq );
				fwdMove *= inv;
				side *= inv;
			}
		}
		else if ( airBraking )
		{
			fwdMove = 0f;
			side = 0f;
		}

		leftMove = -side;
	}

	/// <summary>
	/// 1:1 port of <c>HoverVehicle_SteerVelocity</c> with <c>twkb_hover_vehicle_strafe_enable = 1</c>.
	/// </summary>
	private Vector3 SteerVelocity( float fwdMove, float leftMove, bool airBraking, Vector3 groundFwd, Vector3 groundLeft, float dt )
	{
		_throttle = fwdMove;
		_throttleSide = leftMove;

		var vFwd = Vector3.Dot( _velocity, groundFwd );
		var vLeft = Vector3.Dot( _velocity, groundLeft );

		var targetFwdSpeed = (fwdMove < 0f ? MaxSpeedReverse : MaxSpeedForward) * fwdMove;
		var targetLeftSpeed = MaxSpeedStrafe * leftMove;

		var dvFwd = targetFwdSpeed - vFwd;
		var dvLeft = targetLeftSpeed - vLeft;

		var hoverH = GetHoverHeight( _activeDriver.IsValid() );
		bool onGround = _groundDist < hoverH * 2.0f && _groundNormal.z >= 0.7f;

		// Steep-tilt downhill slide pushoff (prevents sticking on vertical rocks/cliffs)
		var pushSpeed = MaxSpeedForward * 0.9f;
		var steepLimit = TiltMaxDeg - 1.0f;
		if ( MathF.Abs( _groundAngles.x ) > steepLimit )
		{
			onGround = false;
			dvFwd += MathF.CopySign( 1f, _groundAngles.x ) * pushSpeed;
		}
		if ( MathF.Abs( _groundAngles.z ) > steepLimit )
		{
			onGround = false;
			dvLeft -= MathF.CopySign( 1f, _groundAngles.z ) * pushSpeed;
		}

		if ( dvFwd == 0f && dvLeft == 0f )
			return _velocity;

		float decelFactor = airBraking
			? DecelPowerBrake
			: (MathF.Abs( leftMove ) > 0.1f ? DecelStrafe : (vFwd <= 0f ? DecelReverse : DecelForward));

		float accelFwd;
		float accelLeft;

		if ( !onGround )
		{
			accelFwd = _isGliding ? GlideAirAccel : AirAccel;
			if ( airBraking && (dvFwd * vFwd) < 1e-7f )
				accelFwd = DecelPowerBrake;
			accelLeft = _isGliding ? GlideAirAccel : AirAccel;
		}
		else
		{
			accelFwd = (dvFwd * vFwd) >= 1e-7f
				? (fwdMove > 0f ? AccelForward : AccelReverse)
				: decelFactor;
			accelLeft = (dvLeft * vLeft) >= 1e-7f
				? AccelStrafe
				: decelFactor;
		}

		var maxStepFwd = accelFwd * dt;
		var maxStepLeft = accelLeft * dt;
		if ( MathF.Abs( dvFwd ) > maxStepFwd ) dvFwd = MathF.CopySign( maxStepFwd, dvFwd );
		if ( MathF.Abs( dvLeft ) > maxStepLeft ) dvLeft = MathF.CopySign( maxStepLeft, dvLeft );

		return _velocity + groundFwd * dvFwd + groundLeft * dvLeft;
	}

	/// <summary>
	/// 1:1 port of <c>HoverVehicle_UpdateTilt</c> (critically damped <c>SmoothCD</c> on pitch/roll, clamped to ±45°).
	/// </summary>
	private void UpdateTilt( Vector3 tiltGoal, float dt )
	{
		tiltGoal.x += _groundAngles.x;
		tiltGoal.z += _groundAngles.z;

		var errSq = (_smoothTilt - tiltGoal).LengthSquared;
		if ( errSq >= 0.01f || _smoothTiltVel.LengthSquared >= 0.01f )
		{
			float px = _smoothTilt.x, pvx = _smoothTiltVel.x;
			float pz = _smoothTilt.z, pvz = _smoothTiltVel.z;
			SmoothCD( ref px, ref pvx, tiltGoal.x, TiltSmoothTime, dt );
			SmoothCD( ref pz, ref pvz, tiltGoal.z, TiltSmoothTime, dt );
			_smoothTilt = new Vector3( px, 0f, pz );
			_smoothTiltVel = new Vector3( pvx, 0f, pvz );
		}
		else
		{
			_smoothTilt = tiltGoal;
			_smoothTiltVel = Vector3.Zero;
		}

		var clampedPitch = Math.Clamp( _smoothTilt.x, -TiltMaxDeg, TiltMaxDeg );
		var clampedRoll = Math.Clamp( _smoothTilt.z, -TiltMaxDeg, TiltMaxDeg );
		WorldRotation = Rotation.FromYaw( _smoothYaw ) * Rotation.From( new Angles( clampedPitch, 0f, clampedRoll ) );
	}

	/// <summary>
	/// 1:1 port of <c>HoverVehicle_UpdateLookAhead</c>: preemptively detects approaching hills/ramps/curbs
	/// and computes upward lift acceleration so the Trident glides up slopes smoothly.
	/// </summary>
	private void UpdateLookAhead( Rotation groundRot )
	{
		_lookAheadAccel = Vector3.Zero;

		var horizSpeedSq = _velocity.x * _velocity.x + _velocity.y * _velocity.y;
		if ( horizSpeedSq < LookAheadMinSpeed * LookAheadMinSpeed ) return;
		if ( _groundDist >= LookAheadHeight ) return;

		var hoverH = GetHoverHeight( _activeDriver.IsValid() );
		var startPos = WorldPosition + Vector3.Up * (HullCenterZ - MathF.Min( _groundDist, hoverH ) * LookAheadDownFrac);
		var futurePos = startPos + _velocity * LookAheadTime;

		var tr = Scene.Trace.Sphere( 26f, startPos, futurePos )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player" )
			.Run();

		if ( !tr.Hit || tr.StartedSolid ) return;

		// Probe above the obstacle to see if it's a climbable ramp/curb (<= LookAheadStepSize)
		var horizDir = _velocity.WithZ( 0 ).Normal;
		var probeTop = tr.EndPosition + horizDir * 36f + Vector3.Up * LookAheadStepSize;
		var probeDown = probeTop + Vector3.Down * (LookAheadStepSize + 24f);
		var stepTr = Scene.Trace.Sphere( 22f, probeTop, probeDown )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player" )
			.Run();

		if ( !stepTr.Hit || stepTr.StartedSolid || stepTr.Normal.z < 0.65f ) return;

		var riseNeeded = (stepTr.EndPosition.z + hoverH) - (WorldPosition.z + HullCenterZ);
		if ( riseNeeded <= 1f ) return;

		var timeToHit = MathF.Max( 0.08f, tr.Fraction * LookAheadTime );
		var reqAccelZ = 2f * (riseNeeded - _velocity.z * timeToHit) / (timeToHit * timeToHit);
		reqAccelZ = Math.Clamp( reqAccelZ, -LookAheadAccelMax, LookAheadAccelMax );
		_lookAheadAccel = new Vector3( 0f, 0f, reqAccelZ + SvGravity * HoverGravityScale );
	}

	private void ApplyLookAheadAcceleration( float dt )
	{
		if ( _lookAheadAccel.LengthSquared <= 1e-4f ) return;
		var dir = _lookAheadAccel.Normal;
		var curAlong = Vector3.Dot( _velocity, dir );
		if ( curAlong >= LookAheadSpeedMax ) return;

		var remaining = LookAheadSpeedMax - curAlong;
		var deltaV = _lookAheadAccel * dt;
		if ( deltaV.LengthSquared > remaining * remaining )
			deltaV = dir * remaining;
		_velocity += deltaV;
	}

	/// <summary>
	/// Swept multi-plane frictionless hull slide + step-up (<c>HoverVehicle_MovementTrace</c> + <c>HoverVehicle_Collision</c>).
	/// </summary>
	private void MoveAndSlide( float dt )
	{
		var timeLeft = dt;
		var hullOffset = Vector3.Up * HullCenterZ;

		for ( int bump = 0; bump < 3 && timeLeft > 1e-5f; bump++ )
		{
			var move = _velocity * timeLeft;
			if ( move.LengthSquared <= 1e-8f ) break;

			var start = WorldPosition + hullOffset;
			var tr = Scene.Trace.Sphere( HullCapsuleRadius, start, start + move )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "player" )
				.Run();

			if ( tr.StartedSolid )
			{
				// Gently depenetrate upward if embedded in geometry
				WorldPosition += Vector3.Up * 4f;
				_velocity *= 0.5f;
				break;
			}

			if ( !tr.Hit )
			{
				WorldPosition += move;
				break;
			}

			// Advance up to the contact plane
			if ( tr.Fraction > 0.001f )
				WorldPosition += move * MathF.Max( 0f, tr.Fraction - 0.005f );

			// Try step-up over low curbs / stairs when hitting a steep face horizontally
			if ( tr.Normal.z < 0.7f && _velocity.WithZ( 0 ).LengthSquared > 100f )
			{
				var stepStart = WorldPosition + hullOffset + Vector3.Up * HullStepHeight;
				var stepRem = move.WithZ( 0 ) * (1f - tr.Fraction);
				var trUp = Scene.Trace.Sphere( HullCapsuleRadius, WorldPosition + hullOffset, stepStart )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "trigger", "player" )
					.Run();
				if ( !trUp.Hit )
				{
					var trFwd = Scene.Trace.Sphere( HullCapsuleRadius, stepStart, stepStart + stepRem )
						.IgnoreGameObjectHierarchy( GameObject )
						.WithoutTags( "trigger", "player" )
						.Run();
					if ( !trFwd.Hit || trFwd.Fraction > 0.45f )
					{
						var endHigh = stepStart + stepRem * trFwd.Fraction;
						var trDown = Scene.Trace.Sphere( HullCapsuleRadius, endHigh, endHigh + Vector3.Down * HullStepHeight )
							.IgnoreGameObjectHierarchy( GameObject )
							.WithoutTags( "trigger", "player" )
							.Run();
						if ( trDown.Hit && trDown.Normal.z >= 0.7f )
						{
							WorldPosition = trDown.EndPosition - hullOffset;
							timeLeft *= 1f - tr.Fraction;
							continue;
						}
					}
				}
			}

			// HoverVehicle_Collision: head-on impact while boosting triggers boost collision cooldown
			var oldVel = _velocity;
			if ( _isBoosting && tr.Normal.z < 0.7f )
			{
				var horizVel = oldVel.WithZ( 0 );
				var horizNorm = (-tr.Normal).WithZ( 0 );
				if ( horizVel.LengthSquared > 1f && horizNorm.LengthSquared > 1e-4f )
				{
					var cosAngle = Vector3.Dot( horizVel.Normal, horizNorm.Normal );
					if ( cosAngle > MathF.Cos( BoostCollisionToleranceDeg * (MathF.PI / 180f) ) )
						_lastBoostCollisionTime = Time.Now;
				}
			}

			// Zero-friction clip velocity along hit plane (twkf_hover_vehicle_friction = 0.0)
			var vn = Vector3.Dot( _velocity, tr.Normal );
			if ( vn < 0f )
				_velocity -= tr.Normal * (vn * 1.02f);

			// Slight push out from surface to prevent sticking
			WorldPosition += tr.Normal * 0.5f;

			// Impact spark VFX on hard collisions (twkf_hover_vehicle_collision_min_speed_threshold)
			var deltaSpeedSq = (_velocity.WithZ( 0 ) - oldVel.WithZ( 0 )).LengthSquared;
			if ( deltaSpeedSq > 320f * 320f )
				ApexEffects.SpawnImpact( Scene, tr.HitPosition, tr.Normal, ApexAmmoTheme.Energy );

			timeLeft *= 1f - tr.Fraction;
		}
	}

	private void AddViewPunch( float pitchDelta )
	{
		_viewPunchPitch = Math.Clamp( _viewPunchPitch + pitchDelta, -12f, 12f );
	}

	/// <summary>
	/// Respawn / Game Programming Gems 4 critically damped spring (<c>SmoothCD</c>) used in
	/// <c>HoverVehicle_CalcRotation</c> and <c>HoverVehicle_UpdateTilt</c>.
	/// </summary>
	private static void SmoothCD( ref float val, ref float vel, float target, float smoothTime, float dt )
	{
		if ( smoothTime <= 1e-4f )
		{
			val = target;
			vel = 0f;
			return;
		}
		var omega = 2.0f / smoothTime;
		var x = omega * dt;
		var exp = 1.0f / (1.0f + x + 0.48f * x * x + 0.235f * x * x * x);
		var change = val - target;
		var temp = (vel + omega * change) * dt;
		vel = (vel - omega * temp) * exp;
		val = target + (change + temp) * exp;
	}

	private static float GetCameraDistForScaledFov( float fov )
	{
		if ( fov < 70f ) return CamDistAtFov70;
		if ( fov <= 90f ) return CamDistAtFov70 + (CamDistAtFov90 - CamDistAtFov70) * Math.Clamp( (fov - 70f) / 20f, 0f, 1f );
		if ( fov <= 110f ) return CamDistAtFov90 + (CamDistAtFov110 - CamDistAtFov90) * Math.Clamp( (fov - 90f) / 20f, 0f, 1f );
		return CamDistAtFov110;
	}

	private static float RemapClamped( float val, float inMin, float inMax, float outMin, float outMax )
	{
		if ( MathF.Abs( inMax - inMin ) < 1e-6f )
			return val >= inMax ? outMax : outMin;
		var t = Math.Clamp( (val - inMin) / (inMax - inMin), 0f, 1f );
		return outMin + (outMax - outMin) * t;
	}

	private static float SmoothCurve( float t )
	{
		t = Math.Clamp( t, 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	/// <summary>
	/// 1:1 port of <c>HoverVehicle_UpdateAnimation</c> &amp; <c>HoverVehicle_Anim_CheckBraking</c>.
	/// </summary>
	private void UpdateVehicleAnimations( PlayerController driver )
	{
		if ( !_renderer.IsValid() ) return;

		var fwdSpeed = Vector3.Dot( _velocity, WorldRotation.Forward );
		var latSpeed = MathF.Abs( Vector3.Dot( _velocity, WorldRotation.Left ) );
		bool reverseBraking = _throttle < -BrakingThresholdThrottle
			&& _throttle < -MathF.Abs( _throttleSide )
			&& fwdSpeed > BrakingThresholdSpeed
			&& fwdSpeed > latSpeed;
		_brakingEffectsActive = driver.IsValid() && (_wasAirBraking || reverseBraking);

		var speedSq = _velocity.x * _velocity.x + _velocity.y * _velocity.y;
		if ( !driver.IsValid() )
			PlayVehicleAnim( "hovercraft_grounded_idle", "hovercraft_hover_idle" );
		else if ( _brakingEffectsActive )
			PlayVehicleAnim( "hovercraft_breaking_idle", "hovercraft_hover_idle" );
		else if ( _isBoosting || speedSq > 25.0f )
			PlayVehicleAnim( "hovercraft_chase_idle", "hovercraft_hover_idle" );
		else
			PlayVehicleAnim( "hovercraft_hover_idle", "hovercraft_grounded_idle" );

		_animPlayer?.Tick();
	}

	private void PlayVehicleAnim( params string[] exactNames )
	{
		if ( !_renderer.IsValid() || _renderer.Model is null ) return;
		if ( _renderer.Model.GetData<SourceModelSequenceData[]>() is not { Length: > 0 } ) return;
		var sequences = ModelSequences.Of( _renderer.Model );
		foreach ( var target in exactNames )
		{
			var hit = sequences.All.FirstOrDefault( s =>
				s.Name.Equals( target, StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "gladcard", StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "menu_select", StringComparison.OrdinalIgnoreCase ) );
			if ( hit is not null )
			{
				if ( _currentAnim == hit.Name ) return;
				_currentAnim = hit.Name;
				_animPlayer ??= new AnimationPlayer();
				_animPlayer.Ensure( _renderer, [(hit.Name, true)], hit.Name );
				_animPlayer.Play( hit.Name );
				return;
			}
		}
	}

	/// <summary>
	/// Builds the exact Apex Legends Trident VFX groups from <c>cl__sh_hover_vehicle.gnut</c>
	/// (<c>HoverVehicle_AddBoostEffect</c>, <c>HoverVehicle_AddJumpEffect</c>, and <c>ModelFX</c> groups)
	/// attached to the real <c>olympus_hovercraft_trident.rmdl</c> attachment bones.
	/// </summary>
	private void EnsureThrusterVfx()
	{
		if ( _vfxBuilt ) return;
		_vfxBuilt = true;

		// 1. hoverEngineIdle (active whenever driven): 3D afterburner housing + headlights + idle refract + idle brake light
		_idleEngineVfx.AddIfValid( AttachVfx( "ORIGIN", "P_veh_hv1_jet_base", Vector3.Zero ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "FX_LIGHT_FRONT_L_TOP", "P_veh_hv1_headlight_top", new Vector3( 104f, 44f, 28f ) ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "FX_LIGHT_FRONT_R_TOP", "P_veh_hv1_headlight_top", new Vector3( 104f, -44f, 28f ) ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "EXHAUST_REAR", "P_hv1_idle_refract_rear", new Vector3( -108f, 0f, 45f ) ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "EXHAUST_FRONT_L", "P_hv1_idle_refract", new Vector3( 88f, 54f, 14f ) ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "EXHAUST_FRONT_R", "P_hv1_idle_refract", new Vector3( 88f, -54f, 14f ) ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_L", "P_hv1_idle_refract", new Vector3( 20f, 54f, 5f ) ) );
		_idleEngineVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_R", "P_hv1_idle_refract", new Vector3( 20f, -54f, 5f ) ) );
		_brakeIdleLightVfx = AttachVfx( "FX_BRAKE", "P_veh_light_hv1_brake_idle", new Vector3( -106f, 0f, 52f ) );

		// 2. hoverEngineForward (CP1 = (throttle, 0, 0)): twin amber-orange rear exhaust flames + glow
		_forwardJetVfx.AddIfValid( AttachVfx( "EXHAUST_REAR", "P_veh_hv1_jet1_full_CP1", new Vector3( -108f, 0f, 45f ), startEnabled: false ) );

		// 3. hoverEngineReverse (CP1 = (-throttle, 0, 0)): front retro thrusters
		_reverseJetVfx.AddIfValid( AttachVfx( "EXHAUST_FRONT_L", "P_veh_hv1_jet_sm_CP1", new Vector3( 88f, 54f, 14f ), startEnabled: false ) );
		_reverseJetVfx.AddIfValid( AttachVfx( "EXHAUST_FRONT_R", "P_veh_hv1_jet_sm_CP1", new Vector3( 88f, -54f, 14f ), startEnabled: false ) );

		// 4. turn_left / turn_right / strafe_left / strafe_right (CP1 = (|banking|, 0, 0) or glide_effect_intensity)
		_turnLeftVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_R", "P_veh_hv1_jet_sm_CP1", new Vector3( 20f, -54f, 5f ), startEnabled: false ) );
		_turnLeftVfx.AddIfValid( AttachWorldTrailVfx( "WING_TIP_R", "P_veh_contrails_01_CP1", new Vector3( -36f, -72f, 24f ), startEnabled: false ) );

		_turnRightVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_L", "P_veh_hv1_jet_sm_CP1", new Vector3( 20f, 54f, 5f ), startEnabled: false ) );
		_turnRightVfx.AddIfValid( AttachWorldTrailVfx( "WING_TIP_L", "P_veh_contrails_01_CP1", new Vector3( -36f, 72f, 24f ), startEnabled: false ) );

		_strafeLeftVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_R", "P_veh_hv1_jet_sm_CP1", new Vector3( 20f, -54f, 5f ), startEnabled: false ) );
		_strafeLeftVfx.AddIfValid( AttachVfx( "EXHAUST_FRONT_R", "P_veh_hv1_jet_sm_CP1", new Vector3( 88f, -54f, 14f ), startEnabled: false ) );

		_strafeRightVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_L", "P_veh_hv1_jet_sm_CP1", new Vector3( 20f, 54f, 5f ), startEnabled: false ) );
		_strafeRightVfx.AddIfValid( AttachVfx( "EXHAUST_FRONT_L", "P_veh_hv1_jet_sm_CP1", new Vector3( 88f, 54f, 14f ), startEnabled: false ) );

		// 5. brakelight_on: bright red brakelight + side airbrake jets
		_brakingVfx.AddIfValid( AttachVfx( "FX_BRAKE", "P_veh_light_hv1_brake", new Vector3( -106f, 0f, 52f ), startEnabled: false ) );
		_brakingVfx.AddIfValid( AttachVfx( "FX_AIRBRAKE_L", "P_veh_airbrake_SM", new Vector3( 40f, 62f, 20f ), startEnabled: false ) );
		_brakingVfx.AddIfValid( AttachVfx( "FX_AIRBRAKE_R", "P_veh_airbrake_SM", new Vector3( 40f, -62f, 20f ), startEnabled: false ) );

		// 6. HoverVehicle_AddBoostEffect: electric blue afterburners + world-space wingtip boost contrails
		_boostVfx.AddIfValid( AttachVfx( "EXHAUST_REAR", "P_veh_hv1_afterburn", new Vector3( -112f, 0f, 45f ), startEnabled: false ) );
		_boostVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_L", "P_veh_hv1_afterburn_sml", new Vector3( 20f, 54f, 5f ), startEnabled: false ) );
		_boostVfx.AddIfValid( AttachVfx( "EXHAUST_REAR_R", "P_veh_hv1_afterburn_sml", new Vector3( 20f, -54f, 5f ), startEnabled: false ) );
		_boostVfx.AddIfValid( AttachWorldTrailVfx( "WING_TIP_L", "P_veh_contrails_boost", new Vector3( -36f, 72f, 24f ), startEnabled: false ) );
		_boostVfx.AddIfValid( AttachWorldTrailVfx( "WING_TIP_R", "P_veh_contrails_boost", new Vector3( -36f, -72f, 24f ), startEnabled: false ) );
	}

	/// <summary>
	/// Drives CP1 intensity on forward/reverse/turn/strafe/glide thrusters, brakelights/airbrakes, and jump jet lifetime.
	/// </summary>
	private void UpdateMovementVfx( bool hasDriver, float now )
	{
		if ( !_vfxBuilt )
		{
			if ( hasDriver ) EnsureThrusterVfx();
			else return;
		}

		// Stop attached jump jet cleanly once min time elapsed and grounded (or descending without gliding)
		if ( _activeJumpVfx.IsValid() )
		{
			var sinceJump = now - _lastJumpTime;
			if ( sinceJump >= JumpEffectMinTime && (_isOnGround || (_velocity.z < -20f && !_isGliding)) )
			{
				_activeJumpVfx.StopEmission( instant: false );
				_activeJumpVfx = null;
			}
		}

		if ( !hasDriver )
		{
			StopAllDriveVfx();
			return;
		}

		SetGroupActive( _idleEngineVfx, true );
		if ( _brakeIdleLightVfx.IsValid() )
			_brakeIdleLightVfx.GameObject.Enabled = !_brakingEffectsActive;

		// Forward jet (CP1 = throttle): active when accelerating forward (and boosted by slight idle shimmer when moving fast)
		var fwdSpeed = Vector3.Dot( _velocity, WorldRotation.Forward );
		var fwdIntensity = Math.Clamp( MathF.Max( _throttle, fwdSpeed > 80f && !_brakingEffectsActive ? fwdSpeed / MaxSpeedForward * 0.65f : 0f ), 0f, 1f );
		var fwdActive = !_isBoosting && fwdIntensity > 0.05f;
		SetGroupActive( _forwardJetVfx, fwdActive, fwdIntensity );

		// Reverse jets (CP1 = -throttle)
		var revIntensity = Math.Clamp( -_throttle, 0f, 1f );
		SetGroupActive( _reverseJetVfx, !_isBoosting && revIntensity > 0.05f, revIntensity );

		// Turn / Strafe / Glide lateral thrusters & wingtip contrails (CP1 = |banking| or GlideEffectIntensity)
		if ( _isGliding )
		{
			SetGroupActive( _turnLeftVfx, true, GlideEffectIntensity );
			SetGroupActive( _turnRightVfx, true, GlideEffectIntensity );
			SetGroupActive( _strafeLeftVfx, true, GlideEffectIntensity );
			SetGroupActive( _strafeRightVfx, true, GlideEffectIntensity );
		}
		else
		{
			var turnLeftInt = Math.Clamp( -_banking, 0f, 1f );
			var turnRightInt = Math.Clamp( _banking, 0f, 1f );
			var strafeLeftInt = Math.Clamp( -_throttleSide, 0f, 1f );
			var strafeRightInt = Math.Clamp( _throttleSide, 0f, 1f );
			SetGroupActive( _turnLeftVfx, turnLeftInt > 0.12f, turnLeftInt );
			SetGroupActive( _turnRightVfx, turnRightInt > 0.12f, turnRightInt );
			SetGroupActive( _strafeLeftVfx, strafeLeftInt > 0.12f, strafeLeftInt );
			SetGroupActive( _strafeRightVfx, strafeRightInt > 0.12f, strafeRightInt );
		}

		// Airbrake & bright brake light
		SetGroupActive( _brakingVfx, _brakingEffectsActive );
	}

	private void StartJumpJetVfx()
	{
		if ( !Scene.IsValid() ) return;
		if ( _activeJumpVfx.IsValid() )
		{
			_activeJumpVfx.StopEmission( instant: false );
			_activeJumpVfx = null;
		}
		var anchor = CreateAttachmentAnchor( "FX_JUMP_JET", new Vector3( 0f, 0f, 6f ) );
		var go = new GameObject( anchor, true, "trident_vfx_P_veh_hv1_jump" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var player = go.AddComponent<ApexVfxPlayer>();
		player.EffectName = "P_veh_hv1_jump";
		player.Anchor = anchor;
		player.Loop = true;
		player.MaxDuration = 4.0f;
		_activeJumpVfx = player;
	}

	private bool TryGetAttachmentLocal( string attachName, out global::Transform localTx )
	{
		if ( _renderer.IsValid() )
		{
			if ( _renderer.Model?.Attachments?.GetTransform( attachName ) is { } modelTx )
			{
				localTx = modelTx;
				return true;
			}
			if ( _renderer.GetAttachment( attachName ) is { } worldTx )
			{
				localTx = WorldTransform.ToLocal( worldTx );
				return true;
			}
		}
		localTx = global::Transform.Zero;
		return false;
	}

	private GameObject CreateAttachmentAnchor( string attachName, Vector3 localFallback )
	{
		var anchor = new GameObject( GameObject, true, $"trident_attach_{attachName}" );
		anchor.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		if ( TryGetAttachmentLocal( attachName, out var localTx ) )
		{
			anchor.LocalPosition = localTx.Position;
			anchor.LocalRotation = localTx.Rotation;
		}
		else
		{
			anchor.LocalPosition = localFallback;
			anchor.LocalRotation = Rotation.FromYaw( 180f );
		}
		return anchor;
	}

	private ApexVfxPlayer AttachVfx( string attachName, string effectName, Vector3 localFallback, bool startEnabled = true )
	{
		if ( !Scene.IsValid() ) return null;
		var go = new GameObject( GameObject, startEnabled, $"trident_vfx_{effectName}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		if ( TryGetAttachmentLocal( attachName, out var localTx ) )
		{
			go.LocalPosition = localTx.Position;
			go.LocalRotation = localTx.Rotation;
		}
		else
		{
			go.LocalPosition = localFallback;
			go.LocalRotation = Rotation.FromYaw( 180f );
		}
		var player = go.AddComponent<ApexVfxPlayer>();
		player.EffectName = effectName;
		player.Loop = true;
		return player;
	}

	private ApexVfxPlayer AttachWorldTrailVfx( string attachName, string effectName, Vector3 localFallback, bool startEnabled = true )
	{
		if ( !Scene.IsValid() ) return null;
		var anchor = CreateAttachmentAnchor( attachName, localFallback );
		// World-space container so Rope/Distance contrails stream cleanly behind the moving wingtips!
		var go = new GameObject( startEnabled, $"trident_trail_{effectName}_{attachName}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldTransform = global::Transform.Zero;
		var player = go.AddComponent<ApexVfxPlayer>();
		player.EffectName = effectName;
		player.Anchor = anchor;
		player.EmitInWorldSpace = true;
		player.Loop = true;
		return player;
	}

	private void SpawnOneShotVfx( string effectName, Vector3 pos, Rotation rot )
	{
		if ( !Scene.IsValid() ) return;
		var go = new GameObject( true, $"trident_oneshot_{effectName}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = pos;
		go.WorldRotation = rot;
		var player = go.AddComponent<ApexVfxPlayer>();
		player.EffectName = effectName;
		player.Loop = false;
	}

	private static void SetGroupActive( List<ApexVfxPlayer> group, bool active, float cp1Intensity = -1f )
	{
		foreach ( var p in group )
		{
			if ( !p.IsValid() ) continue;
			if ( p.EmitInWorldSpace )
			{
				// For world-space wingtip contrails, pause/resume emission so existing ribbon smoothly fades out!
				if ( active && !p.GameObject.Enabled )
					p.GameObject.Enabled = true;
				p.SetEmissionPaused( !active );
			}
			else
			{
				if ( p.GameObject.Enabled != active )
					p.GameObject.Enabled = active;
			}
			if ( cp1Intensity >= 0f )
				p.SetControlPointVector( 1, new Vector3( cp1Intensity, 0f, 0f ) );
		}
	}

	private void SetBoostVfx( bool active )
	{
		SetGroupActive( _boostVfx, active );
	}

	private void StopAllDriveVfx()
	{
		SetGroupActive( _idleEngineVfx, false );
		if ( _brakeIdleLightVfx.IsValid() ) _brakeIdleLightVfx.GameObject.Enabled = false;
		SetGroupActive( _forwardJetVfx, false, 0f );
		SetGroupActive( _reverseJetVfx, false, 0f );
		SetGroupActive( _turnLeftVfx, false, 0f );
		SetGroupActive( _turnRightVfx, false, 0f );
		SetGroupActive( _strafeLeftVfx, false, 0f );
		SetGroupActive( _strafeRightVfx, false, 0f );
		SetGroupActive( _brakingVfx, false );
		SetGroupActive( _boostVfx, false );
		if ( _activeJumpVfx.IsValid() )
		{
			_activeJumpVfx.StopEmission( instant: false );
			_activeJumpVfx = null;
		}
	}

	private void StopEngineAudio()
	{
		foreach ( var h in _engineSounds )
			if ( h.IsValid() ) h.Stop( 0.25f );
		_engineSounds.Clear();
	}

	protected override void OnDestroy()
	{
		EjectAll();
		StopAllDriveVfx();
		foreach ( var p in _turnLeftVfx ) if ( p.IsValid() && p.EmitInWorldSpace ) p.GameObject.Destroy();
		foreach ( var p in _turnRightVfx ) if ( p.IsValid() && p.EmitInWorldSpace ) p.GameObject.Destroy();
		foreach ( var p in _boostVfx ) if ( p.IsValid() && p.EmitInWorldSpace ) p.GameObject.Destroy();
		StopEngineAudio();
	}
}

file static class ListExtensions
{
	public static void AddIfValid( this List<ApexVfxPlayer> list, ApexVfxPlayer player )
	{
		if ( player.IsValid() ) list.Add( player );
	}
}

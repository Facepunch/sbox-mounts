using System;
using System.Collections.Generic;
using Sandbox.Movement;

namespace Source1.R2;

/// <summary>
/// Contents-neutral collision helpers for Pilot movement. Only trigger, projectile and player are excluded in the
/// trace filter so the engine's eight TagExclude slots stay clear for MapClipRules; r2_nowallrun is filtered on the hit.
/// </summary>
internal static class R2CollisionQueries
{
	internal const string NoWallrunTag = "r2_nowallrun";
	static readonly string[] IgnoreTags = ["trigger", "projectile", "player"];

	internal static SceneTrace Filter( SceneTrace trace, GameObject owner ) =>
		trace.IgnoreGameObjectHierarchy( owner ).WithoutTags( IgnoreTags );

	internal static bool IsNoWallrun( in SceneTraceResult hit ) =>
		hit.GameObject.IsValid() && hit.GameObject.Tags.Has( NoWallrunTag );

	internal static bool IsRunnableWallHit( in SceneTraceResult hit ) =>
		hit.Hit && !hit.StartedSolid && PilotParkourRules.IsValidWallNormal( hit.Normal ) && !IsNoWallrun( hit );

	internal static SceneTraceResult RunSolid( SceneTrace trace, GameObject owner ) => Filter( trace, owner ).Run();

	static SceneTraceResult RunWall( SceneTrace trace, GameObject owner )
	{
		var hit = RunSolid( trace, owner );
		return hit.Hit && IsNoWallrun( hit ) ? default : hit;
	}

	internal static SceneTraceResult WallRay( Scene scene, GameObject owner, Vector3 start, Vector3 end ) =>
		RunWall( scene.Trace.Ray( start, end ), owner );

	internal static SceneTraceResult WallSphere( Scene scene, GameObject owner, float radius, Vector3 start, Vector3 end ) =>
		RunWall( scene.Trace.Sphere( radius, start, end ), owner );

	internal static SceneTraceResult WallBox( Scene scene, GameObject owner, BBox box, Vector3 start, Vector3 end ) =>
		RunWall( scene.Trace.Box( box, start, end ), owner );

	internal static SceneTraceResult HullBox( Scene scene, GameObject owner, BBox box, Vector3 start, Vector3 end ) =>
		RunSolid( scene.Trace.Box( box, start, end ), owner );
}

/// <summary>
/// Active Sandbox MoveMode implementing retail Pilot parkour: ground/air movement, jump and double jump,
/// wallrun, slide, ledge mantle, static convex hull sweep-and-slide, and zipline riding.
/// </summary>
[Title( "Titanfall 2 Pilot MoveMode" ), Category( "Titanfall 2" )]
public sealed partial class PilotMoveMode : MoveMode
{
	const int ActivePriority = 40;
	const float GroundAccel = 2500f;
	const float GroundDecel = 1500f;
	const float JumpBufferSeconds = 0.13f;
	const float MaxMotionSubstepSeconds = 0.05f;

	[Property] public PilotParkour Parkour { get; set; }

	internal PilotSettings Settings => Parkour.IsValid() ? Parkour.Settings : PilotSettings.RetailDefault;
	// PlayerController.BodyRadius is the full hull width; half-width is BodyRadius * 0.5f.
	internal float BodyHalfWidth => Math.Clamp( Controller.BodyRadius * 0.5f, 6f, 24f );
	internal float PilotHullHalfWidth => MathF.Max( 4f, BodyHalfWidth - 0.5f );

	internal readonly PilotWallrunController Wallrun = new();
	internal readonly PilotSlideController Slide = new();
	internal readonly PilotStaticMoveController StaticMove = new();
	internal readonly PilotMantleController Mantle = new();
	readonly PilotThirdPersonPoseController _thirdPersonPose = new();

	bool _hasSavedHostHull;
	bool _pilotHullApplied;
	float _savedBodyRadius;
	float _savedBodyHeight;
	float _savedDuckedHeight;
	float _savedEyeDistanceFromTop;
	float? _savedDuckedEyeDistanceFromTop;

	TimeSince _sinceJumpPressed = 10f;
	TimeSince _sinceDuckPressed = 10f;
	bool _jumpBuffered;
	bool _duckBuffered;
	bool _wasGrounded;
	float _peakFallSpeed;

	int _doubleJumpsRemaining = 1;
	TimeSince _sinceGrounded = 10f;
	bool _canCoyoteJump;
	bool _engineGroundJumpFired;
	bool _engineJumpWasSliding;
	bool _engineJumpSlideBoosted;
	float _engineJumpSlideBoostDelta;
	float _engineJumpSlideElapsed;
	bool _engineJumpFullyDucked;
	bool _engineJumpIsSkipping;
	Vector3 _engineJumpGroundNormal = Vector3.Up;
	bool _engineJumpWasWall;
	Vector3 _beforeEngineJumpVelocity;
	bool _applyingPilotJump;
	bool _jumpHeld;

	PilotDuckState _duckState;
	PilotDuckViewState _duckView;
	double _lastLandTime = double.NegativeInfinity;
	double _lastWalkOffTime = double.NegativeInfinity;
	float _wallrunBlend;
	float _signedWallrunBlend;
	int _lastWallSide;

	bool _jetUsedThisAirtime;
	bool _freefallPlayed;
	float _freefallDownTime;

	TimeUntil _wallRepelUntil;
	bool _hasPreviousWall;
	Vector3 _prevWallNormal;
	Vector3 _prevWallPos;

	double _jumpSteeringTime = double.NegativeInfinity;
	int _jumpSteeringButtons;
	bool _jumpSteeringPendingPress;
	bool _jumpSteeringStepPress;

	Vector3 _rawInput;
	Vector3 _wishDir;
	bool _wantsSprint;
	TitanPilot _titanHook;

	internal Vector3 RawInput => _rawInput;
	internal Vector3 WishDir => _wishDir;
	internal bool HasJumpBuffered => _jumpBuffered;

	public override int Score( PlayerController controller )
	{
		if ( !Enabled || !controller.IsValid() ) return -100;
		Parkour ??= GetComponent<PilotParkour>();
		if ( Parkour is not { IsValid: true, Active: true, Equipped: true } ) return -100;
		if ( controller.IsSwimming ) return -100;
		if ( GetComponent<TitanPilot>() is { State: not TitanPilot.States.Pilot } ) return -100;
		if ( GetComponentInParent<ISitTarget>( false ) is not null ) return -100;
		return ActivePriority;
	}

	public override bool AllowGrounding => !Wallrun.IsActive && !Mantle.IsActive && !IsZiplining;
	public override bool AllowFalling => !Wallrun.IsActive && !Mantle.IsActive && !IsZiplining;
	protected override bool SmoothInput => false;

	public override bool IsStandableSurface( in SceneTraceResult result ) =>
		result.Normal.z >= PilotParkourRules.WalkableNormalZ;

	void HookTitanBodyRestore()
	{
		UnhookTitanBodyRestore();
		_titanHook = GetComponent<TitanPilot>();
		if ( _titanHook.IsValid() ) _titanHook.BeforeApplyTitanBody += RestoreHostHullDimensions;
	}

	void UnhookTitanBodyRestore()
	{
		if ( _titanHook is not null ) _titanHook.BeforeApplyTitanBody -= RestoreHostHullDimensions;
		_titanHook = null;
	}

	public override void OnModeBegin()
	{
		HookTitanBodyRestore();
		TryApplyPilotHullDimensions();
		ResetJumpSteering();
		_doubleJumpsRemaining = 1;
		_wasGrounded = Controller.IsValid() && Controller.IsOnGround;
		_canCoyoteJump = _wasGrounded;
		_engineGroundJumpFired = false;
		_engineJumpWasSliding = false;
		_engineJumpFullyDucked = false;
		_engineJumpIsSkipping = false;
		_engineJumpGroundNormal = Vector3.Up;
		_engineJumpWasWall = false;
		_duckState.Reset( Controller.IsValid() && Controller.IsDucking );
		_duckView.Reset();
		_lastLandTime = double.NegativeInfinity;
		_lastWalkOffTime = double.NegativeInfinity;
		_jumpHeld = Controller.IsValid() && Controller.UseInputControls && Input.Down( "jump" );
		ConsumeJumpBuffer();
		_duckBuffered = false;
		_sinceDuckPressed = 10f;
		_rawInput = Vector3.Zero;
		_wishDir = Vector3.Zero;
		_wantsSprint = false;
		_peakFallSpeed = 0f;
		_wallrunBlend = 0f;
		_signedWallrunBlend = 0f;
		_lastWallSide = 0;
		_thirdPersonPose.Reset();
		ResetFreefallAudioGate();
		Wallrun.Reset();
		Slide.Reset();
		Mantle.Reset();
		StaticMove.Reset();
		ResetZipline();
		Parkour?.NotifyModeActive( true );
		SyncParkourState();
	}

	public override void OnModeEnd( MoveMode next )
	{
		UnhookTitanBodyRestore();
		RestoreHostHullDimensions();
		ResetJumpSteering();
		Wallrun.End( this );
		Slide.End( this, playStopSound: false );
		Slide.Reset();
		Mantle.Reset();
		StaticMove.Reset();
		ResetZipline();
		_thirdPersonPose.Reset();
		ResetFreefallAudioGate();
		_engineGroundJumpFired = false;
		_duckState.Reset();
		_duckView.Reset();
		_lastLandTime = double.NegativeInfinity;
		_lastWalkOffTime = double.NegativeInfinity;
		_wallrunBlend = 0f;
		_signedWallrunBlend = 0f;
		_lastWallSide = 0;
		Parkour?.ResetThirdPersonBodyVisual();
		Parkour?.NotifyModeActive( false );
		SyncParkourState();
	}

	protected override void OnDisabled()
	{
		UnhookTitanBodyRestore();
		RestoreHostHullDimensions();
		StopMovementState();
		Mantle.DisposePresentation();
	}

	protected override void OnDestroy()
	{
		UnhookTitanBodyRestore();
		RestoreHostHullDimensions();
		StopMovementState();
		Mantle.DisposePresentation();
	}

	void StopMovementState()
	{
		Wallrun.End( this );
		Slide.End( this, playStopSound: false );
		Slide.Reset();
		Mantle.Reset();
		ResetZipline();
		StaticMove.Reset();
		_thirdPersonPose.Reset();
		ResetFreefallAudioGate();
		Parkour?.ResetThirdPersonBodyVisual();
		Parkour?.StopWallrunJetSound();
		Parkour?.StopFreefallJetSound();
		Parkour?.NotifyModeActive( false );
	}

	void TryApplyPilotHullDimensions()
	{
		if ( IsProxy || !Controller.IsValid() ) return;
		if ( !_hasSavedHostHull )
		{
			_savedBodyRadius = Controller.BodyRadius;
			_savedBodyHeight = Controller.BodyHeight;
			_savedDuckedHeight = Controller.DuckedHeight;
			_savedEyeDistanceFromTop = Controller.EyeDistanceFromTop;
			_savedDuckedEyeDistanceFromTop = Controller.DuckedEyeDistanceFromTop;
			_hasSavedHostHull = true;
		}

		if ( _pilotHullApplied ) return;

		var settings = Settings;
		var targetWidth = Math.Clamp( settings.HullWidth, 16f, 48f );
		var targetStandHeight = Math.Clamp( settings.StandHeight, 48f, 96f );
		var targetCrouchHeight = Math.Clamp( settings.CrouchHeight, 28f, targetStandHeight - 8f );
		var targetStandEyeFromTop = Math.Clamp( targetStandHeight - settings.StandViewHeight, 4f, 24f );
		var targetCrouchEyeFromTop = Math.Clamp( targetCrouchHeight - settings.CrouchViewHeight, 4f, 24f );

		var expandingWidth = targetWidth > Controller.BodyRadius + 0.1f;
		var expandingHeight = Controller.IsDucking
			? targetCrouchHeight > Controller.DuckedHeight + 0.1f
			: targetStandHeight > Controller.BodyHeight + 0.1f;
		if ( expandingWidth || expandingHeight )
		{
			var checkHalfWidth = MathF.Max( 4f, targetWidth * 0.5f - 0.25f );
			var checkHeight = MathF.Max( 24f, (Controller.IsDucking ? targetCrouchHeight : targetStandHeight) - 0.25f );
			var clearance = TraceBoxHull( WorldPosition, WorldPosition, checkHalfWidth, checkHeight );
			if ( clearance.StartedSolid || clearance.Hit ) return;
		}

		Controller.BodyRadius = targetWidth;
		Controller.BodyHeight = targetStandHeight;
		Controller.DuckedHeight = targetCrouchHeight;
		Controller.EyeDistanceFromTop = targetStandEyeFromTop;
		Controller.DuckedEyeDistanceFromTop = targetCrouchEyeFromTop;
		_pilotHullApplied = true;
	}

	void RestoreHostHullDimensions()
	{
		if ( !_hasSavedHostHull || !Controller.IsValid() ) return;
		Controller.BodyRadius = _savedBodyRadius;
		Controller.BodyHeight = _savedBodyHeight;
		Controller.DuckedHeight = _savedDuckedHeight;
		Controller.EyeDistanceFromTop = _savedEyeDistanceFromTop;
		Controller.DuckedEyeDistanceFromTop = _savedDuckedEyeDistanceFromTop;
		_hasSavedHostHull = false;
		_pilotHullApplied = false;
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || !Controller.IsValid() || Controller.Mode != this || !Controller.UseInputControls ) return;
		ClampMantleEyeAngles();
		CaptureJumpInput();
		CaptureJumpSteeringInput();
		if ( !string.IsNullOrWhiteSpace( Controller.DuckButton ) && Input.Pressed( Controller.DuckButton ) )
		{
			_duckBuffered = true;
			_sinceDuckPressed = 0f;
		}
	}

	internal void ClampMantleEyeAngles()
	{
		if ( IsProxy || !Controller.IsValid() || !Mantle.IsActive || Mantle.WallNormal.WithZ( 0 ).LengthSquared < 0.01f ) return;
		var angles = Controller.EyeAngles;
		var clamped = PilotParkourRules.ClampMantleViewYaw( angles.yaw, Mantle.WallNormal );
		if ( MathF.Abs( Angles.NormalizeAngle( clamped - angles.yaw ) ) > 0.001f )
			Controller.EyeAngles = angles.WithYaw( clamped );
	}

	void CaptureJumpInput()
	{
		if ( !Controller.IsValid() || !Controller.UseInputControls ) return;
		var down = Input.Down( "jump" );
		if ( Input.Pressed( "jump" ) && !_jumpHeld )
		{
			_jumpBuffered = true;
			_sinceJumpPressed = 0f;
		}
		_jumpHeld = down;
	}

	internal bool DuckHeld()
	{
		if ( !Controller.IsValid() || !Controller.UseInputControls || string.IsNullOrWhiteSpace( Controller.DuckButton ) ) return false;
		return Input.Down( Controller.DuckButton );
	}

	public override void UpdateRigidBody( Rigidbody body )
	{
		if ( !body.IsValid() ) return;
		var dynamicSupport = Controller.IsOnGround && Controller.GroundIsDynamic;
		// The pilot motor applies retail 600 u/s^2 gravity explicitly; dynamic ground keeps native gravity.
		body.Gravity = dynamicSupport;
		body.LinearDamping = 0f;
		body.AngularDamping = 1f;
		if ( Controller.FeetCollider.IsValid() && !dynamicSupport )
			Controller.FeetCollider.Friction = 0f;
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		var settings = Settings;
		var flatInput = input.WithZ( 0 );
		if ( flatInput.LengthSquared > 1f ) flatInput = flatInput.Normal;
		_rawInput = flatInput;

		var eyeFlat = Rotation.FromYaw( eyes.Yaw() );
		var worldWish = (eyeFlat * flatInput).WithZ( 0 );
		_wishDir = worldWish;

		var duckHeld = DuckHeld();
		var weaponModifier = GetComponent<BaseInventoryComponent>()?.ActiveItem as IWeaponMovementModifier;
		var weaponBlocksSprint = weaponModifier is { BlocksSprint: true };
		var weaponMoveScale = weaponModifier is not null ? Math.Clamp( weaponModifier.MoveSpeedScale, 0.2f, 1f ) : 1f;

		_wantsSprint = PilotParkourRules.WantsEquippedSprint( flatInput, duckHeld || Controller.IsDucking,
			Slide.IsActive || Mantle.IsActive || IsZiplining || weaponBlocksSprint );

		var targetSpeed = Wallrun.IsActive ? settings.WallrunMaxSpeedHorizontal
			: Slide.IsActive ? MathF.Max( settings.SlideStopSpeed, Controller.Velocity.WithZ( 0 ).Length )
			: Controller.IsDucking ? settings.CrouchSpeed * weaponMoveScale
			: _wantsSprint ? settings.SprintSpeed * weaponMoveScale
			: settings.WalkSpeed * weaponMoveScale;
		return worldWish * targetSpeed;
	}

	public override void AddVelocity()
	{
		if ( !Controller.IsValid() || !Controller.Body.IsValid() ) return;
		var body = Controller.Body;
		var settings = Settings;
		var totalDt = MathF.Max( Time.Delta, 0.0001f );
		CaptureJumpInput();
		BeginJumpSteeringStep();
		if ( _jumpBuffered && _sinceJumpPressed > JumpBufferSeconds ) _jumpBuffered = false;

		if ( StepZiplineMovement( totalDt ) ) return;

		if ( _engineGroundJumpFired )
		{
			_engineGroundJumpFired = false;
			var jumpDt = MathF.Min( totalDt, MaxMotionSubstepSeconds );
			if ( _engineJumpWasWall && Wallrun.IsActive )
			{
				body.Velocity = _beforeEngineJumpVelocity;
				ExecuteWallkick( jumpDt );
				return;
			}
			var preJump = _beforeEngineJumpVelocity.WithZ( _beforeEngineJumpVelocity.z - settings.Gravity * jumpDt * 0.5f );
			var jumped = _engineJumpWasSliding
				? PilotParkourRules.ComputeSlideJumpVelocity( preJump,
					_engineJumpSlideBoosted, _engineJumpSlideBoostDelta, _engineJumpSlideElapsed, settings,
					_engineJumpFullyDucked, _engineJumpIsSkipping, _engineJumpGroundNormal )
				: PilotParkourRules.ComputeGroundJumpVelocity( preJump, _engineJumpGroundNormal,
					settings.JumpHeight, _engineJumpIsSkipping, settings );
			RecordJumpForSteering();
			body.Velocity = FinishJumpTickVelocity( jumped, settings, jumpDt );
			_wasGrounded = false;
			_lastWalkOffTime = double.NegativeInfinity;
			Controller.PreventGrounding( 0.15f );
			RecordJetUse();
			Parkour?.StopFreefallJetSound();
			Parkour?.PlayMovementSound( "human_jump_default" );
			Parkour?.NotifyJump( false );
			SyncParkourState();
			return;
		}

		if ( _jumpBuffered && Wallrun.IsActive )
		{
			ConsumeJumpBuffer();
			ExecuteWallkick( MathF.Min( totalDt, MaxMotionSubstepSeconds ) );
			return;
		}

		var remaining = totalDt;
		while ( remaining > 0.00001f )
		{
			var dt = MathF.Min( remaining, MaxMotionSubstepSeconds );
			remaining -= dt;
			if ( StepMotionSubstep( body, settings, dt ) )
				break;
		}
	}

	bool StepMotionSubstep( Rigidbody body, in PilotSettings settings, float dt )
	{
		UpdateParkourState( dt );
		ClampMantleEyeAngles();

		if ( Mantle.IsActive )
		{
			if ( !Mantle.TryVaultCancel( this, dt ) )
				body.Velocity = Vector3.Zero;
			return true;
		}

		if ( Wallrun.IsActive )
		{
			if ( _jumpBuffered )
			{
				ConsumeJumpBuffer();
				ExecuteWallkick( dt );
				return true;
			}
			Wallrun.StepVelocity( this, body, dt );
			return false;
		}

		var grounded = Controller.IsOnGround;
		var duckHeld = DuckHeld();

		if ( _jumpBuffered && TryExecuteBufferedJump( body, settings, grounded, dt ) )
			return true;

		if ( Slide.StepVelocity( this, body, grounded, duckHeld, dt ) )
			return false;

		if ( grounded )
		{
			StepGroundVelocity( body, dt );
		}
		else
		{
			body.Velocity = PilotParkourRules.StepAirVelocity(
				body.Velocity, _wishDir, settings.AirSpeed, settings.AirAcceleration, settings.Gravity, dt, ApplyJumpSteering );
		}
		return false;
	}

	public override void PrePhysicsStep()
	{
		if ( !Controller.IsValid() || Mantle.IsActive || IsZiplining ) return;
		if ( Wallrun.IsActive )
		{
			Wallrun.TryGlideObstacle( this );
			StaticMove.Prepare( this, Time.Delta );
			return;
		}
		if ( Controller.IsOnGround )
			TrySteppingUp( Settings.StepHeight );
		StaticMove.Prepare( this, Time.Delta );
	}

	public override void PostPhysicsStep()
	{
		if ( !Controller.IsValid() || Mantle.IsActive || IsZiplining ) return;
		StaticMove.Finish( this );
		if ( Wallrun.IsActive )
			Wallrun.StickToWall( this );
		else if ( Controller.IsOnGround )
			StickToGround( Settings.StepHeight );
		SyncParkourState();
	}

	public override void OnJump()
	{
		if ( _applyingPilotJump || Mantle.IsActive || IsZiplining || !Controller.IsValid() || !Controller.Body.IsValid() ) return;
		var settings = Settings;
		var isGrounded = Controller.IsOnGround;
		var duckHeld = DuckHeld();
		if ( isGrounded )
		{
			if ( !_wasGrounded )
			{
				_lastLandTime = Time.NowDouble;
				if ( duckHeld && !Slide.IsActive )
				{
					var landingRelative = UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity );
					if ( PilotParkourRules.CanStartSlide( landingRelative, EyeForwardFlat(), _wishDir, isLanding: true, settings ) )
						Slide.Start( this );
				}
			}
			_doubleJumpsRemaining = 1;
			_hasPreviousWall = false;
			_peakFallSpeed = 0f;
		}
		_lastWalkOffTime = double.NegativeInfinity;
		_engineGroundJumpFired = true;
		_engineJumpWasSliding = Slide.IsActive;
		_engineJumpSlideBoosted = Slide.HasActiveBoost;
		_engineJumpSlideBoostDelta = Slide.BoostDelta;
		_engineJumpSlideElapsed = Slide.ElapsedSinceStart;
		_engineJumpFullyDucked = _duckState.IsFullyDucked;
		_engineJumpIsSkipping = isGrounded && (Time.NowDouble - _lastLandTime) < PilotParkourRules.SkipTime;
		_engineJumpGroundNormal = isGrounded ? Controller.GroundNormal : Vector3.Up;
		_engineJumpWasWall = Wallrun.IsActive;
		_beforeEngineJumpVelocity = isGrounded
			? UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity ) + Controller.GroundVelocity
			: Controller.Body.Velocity;
		_jumpHeld = true;
		Slide.End( this, playStopSound: false );
		ConsumeJumpBuffer();
		_canCoyoteJump = false;
	}

	Vector3 FinishJumpTickVelocity( Vector3 velocity, in PilotSettings settings, float dt )
	{
		var v = PilotParkourRules.ApplyAirAcceleration( velocity, _wishDir, settings.AirSpeed, settings.AirAcceleration, dt );
		v = ApplyWindowHint( ApplyJumpSteering( v ) );
		return v.WithZ( v.z - settings.Gravity * dt * 0.5f );
	}

	internal void ApplyPilotJump( Vector3 velocity, float preventGrounding, float dt = 0f )
	{
		var stepDt = dt > 0f ? dt : Math.Clamp( Time.Delta, 0.0001f, MaxMotionSubstepSeconds );
		_applyingPilotJump = true;
		try
		{
			Controller.Jump( Vector3.Up );
		}
		finally
		{
			_applyingPilotJump = false;
		}
		Controller.Body.Velocity = velocity;
		RecordJumpForSteering();
		Controller.Body.Velocity = FinishJumpTickVelocity( velocity, Settings, stepDt );
		_wasGrounded = false;
		_canCoyoteJump = false;
		_lastWalkOffTime = double.NegativeInfinity;
		Controller.RestoreGrounding();
		Controller.PreventGrounding( preventGrounding );
		Controller.OnJumped();
		RecordJetUse();
		Parkour?.StopFreefallJetSound();
	}

	protected override void OnRotateRenderBody( SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() || !Controller.IsValid() ) return;
		_thirdPersonPose.RotateRenderBody( this, renderer, base.OnRotateRenderBody );
	}

	protected override void OnUpdateAnimatorVelocity( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorVelocity( renderer );
		if ( !renderer.IsValid() || !Controller.IsValid() ) return;
		PilotThirdPersonPoseController.UpdateAnimatorVelocity( this, renderer, PilotParkour.SetBodyAnimatorFloat );
	}

	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorState( renderer );
		if ( !renderer.IsValid() || !Controller.IsValid() ) return;
		_thirdPersonPose.UpdateAnimatorState( this, renderer,
			PilotParkour.SetBodyAnimatorInt, PilotParkour.SetBodyAnimatorBool, PilotParkour.SetBodyAnimatorFloat );
	}

	bool TryExecuteBufferedJump( Rigidbody body, in PilotSettings settings, bool grounded, float dt )
	{
		var canGroundJump = grounded || (_canCoyoteJump && _sinceGrounded <= settings.JumpGracePeriod);
		if ( Slide.IsActive && canGroundJump )
		{
			ConsumeJumpBuffer();
			_canCoyoteJump = false;
			var isSkipping = grounded && (Time.NowDouble - _lastLandTime) < PilotParkourRules.SkipTime;
			var groundNormal = grounded ? Controller.GroundNormal : Vector3.Up;
			var baseVel = grounded
				? UnprojectFromGroundPlane( body.Velocity - Controller.GroundVelocity ) + Controller.GroundVelocity
				: body.Velocity;
			baseVel.z -= settings.Gravity * dt * 0.5f;
			var hop = PilotParkourRules.ComputeSlideJumpVelocity(
				baseVel, Slide.HasActiveBoost, Slide.BoostDelta, Slide.ElapsedSinceStart, settings,
				_duckState.IsFullyDucked, isSkipping, groundNormal );
			Slide.ConsumeBoost();
			Slide.End( this, playStopSound: false );
			ApplyPilotJump( hop, 0.15f, dt );
			Parkour?.PlayMovementSound( "human_jump_default" );
			Parkour?.NotifyJump( false );
			SyncParkourState();
			return true;
		}

		if ( canGroundJump )
		{
			ConsumeJumpBuffer();
			_canCoyoteJump = false;
			var isSkipping = grounded && (Time.NowDouble - _lastLandTime) < PilotParkourRules.SkipTime;
			var groundNormal = grounded ? Controller.GroundNormal : Vector3.Up;
			var baseVel = grounded
				? UnprojectFromGroundPlane( body.Velocity - Controller.GroundVelocity ) + Controller.GroundVelocity
				: body.Velocity;
			baseVel.z -= settings.Gravity * dt * 0.5f;
			var jumped = PilotParkourRules.ComputeGroundJumpVelocity( baseVel, groundNormal, settings.JumpHeight, isSkipping, settings );
			ApplyPilotJump( jumped, 0.15f, dt );
			_sinceGrounded = settings.JumpGracePeriod + 1f;
			Parkour?.PlayMovementSound( "human_jump_default" );
			Parkour?.NotifyJump( false );
			SyncParkourState();
			return true;
		}

		if ( _doubleJumpsRemaining > 0 )
		{
			ConsumeJumpBuffer();
			_doubleJumpsRemaining--;
			_canCoyoteJump = false;
			var preVel = body.Velocity.WithZ( body.Velocity.z - settings.Gravity * dt * 0.5f );
			ApplyPilotJump( PilotParkourRules.ComputeDoubleJumpVelocity( preVel, _wishDir, settings ), 0.12f, dt );
			Parkour?.NotifyJump( true );
			SyncParkourState();
			return true;
		}

		return false;
	}

	void UpdateParkourState( float dt )
	{
		if ( !_pilotHullApplied ) TryApplyPilotHullDimensions();

		var settings = Settings;
		if ( _jumpBuffered && _sinceJumpPressed > JumpBufferSeconds ) _jumpBuffered = false;
		if ( _duckBuffered && _sinceDuckPressed > JumpBufferSeconds ) _duckBuffered = false;

		var grounded = Controller.IsOnGround && !Wallrun.IsActive && !Mantle.IsActive;
		var duckHeld = DuckHeld();
		var forcedSlideDuck = Slide.IsActive && Controller.Body.Velocity.WithZ( 0 ).LengthSquared > settings.SlideMaxStopSpeed * settings.SlideMaxStopSpeed;
		_duckState.Step( duckHeld || forcedSlideDuck, Slide.IsActive, dt );
		_duckView.Sample( Time.NowDouble, Controller.IsDucking || Slide.IsActive, fastDown: Slide.IsActive );

		if ( grounded && !_wasGrounded )
		{
			_lastLandTime = Time.NowDouble;
			_lastWalkOffTime = double.NegativeInfinity;
			_doubleJumpsRemaining = 1;
			_canCoyoteJump = true;
			_hasPreviousWall = false;
			Parkour?.NotifyLanding( _peakFallSpeed );
			_peakFallSpeed = 0f;

			var landingRelative = UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity );
			if ( duckHeld && !Slide.IsActive && PilotParkourRules.CanStartSlide(
				landingRelative, EyeForwardFlat(), _wishDir, isLanding: true, settings ) )
				Slide.Start( this );
		}
		else if ( !grounded && _wasGrounded )
		{
			_lastWalkOffTime = Time.NowDouble;
		}

		if ( grounded )
		{
			_sinceGrounded = 0f;
			_canCoyoteJump = true;
			_peakFallSpeed = 0f;
		}
		else if ( -Controller.Body.Velocity.z > _peakFallSpeed )
		{
			_peakFallSpeed = -Controller.Body.Velocity.z;
		}
		_wasGrounded = grounded;

		if ( Slide.IsActive )
		{
			Controller.UpdateDucking( true );
		}
		else if ( grounded && (_duckBuffered || duckHeld) )
		{
			var groundRelative = UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity );
			if ( PilotParkourRules.CanStartSlide( groundRelative, EyeForwardFlat(), _wishDir, isLanding: false, settings ) )
			{
				Slide.Start( this );
				Controller.UpdateDucking( true );
			}
		}

		// Compatibility cushion when the host has no separable fall-damage component.
		if ( Parkour is not { HasFallDamageProtection: true } && !grounded && !Wallrun.IsActive && !Mantle.IsActive
			&& Controller.Body.Velocity.z < -PilotParkourRules.FallCushionTriggerSpeed )
		{
			var dropDist = MathF.Abs( Controller.Body.Velocity.z ) * dt + 14f;
			var groundProbe = TracePilotHull( WorldPosition + Vector3.Up * 2f, WorldPosition - Vector3.Up * dropDist );
			if ( groundProbe.Hit && !groundProbe.StartedSolid && groundProbe.Normal.z >= PilotParkourRules.WalkableNormalZ )
			{
				var v = Controller.Body.Velocity;
				Controller.Body.Velocity = v.WithZ( PilotParkourRules.CushionFallSpeed( v.z ) );
			}
		}

		if ( Mantle.IsActive )
		{
			Wallrun.ClearPrediction();
			Mantle.Step( this, dt );
		}
		else if ( Wallrun.IsActive )
		{
			Wallrun.ClearPrediction();
			Wallrun.UpdateAttachment( this, dt );
		}
		else if ( !grounded && !IsZiplining )
		{
			if ( !Mantle.TryStart( this ) )
			{
				if ( Wallrun.TryStart( this ) )
					Wallrun.ClearPrediction();
				else
					Wallrun.UpdateTiltPrediction( this );
			}
			else
			{
				Wallrun.ClearPrediction();
			}
		}
		else
		{
			Wallrun.ClearPrediction();
		}

		UpdateFreefallAudioGate( grounded, dt );
		Slide.UpdateBlend( dt );
		if ( Wallrun.IsActive )
		{
			var activeSide = (int)MathF.Round( Wallrun.WallSide );
			if ( activeSide != 0 ) _lastWallSide = activeSide;
		}
		var blendStep = Math.Clamp( dt * 12f, 0f, 1f );
		_wallrunBlend = MathX.Lerp( _wallrunBlend, Wallrun.IsActive ? 1f : 0f, blendStep, true );
		_signedWallrunBlend = MathX.Lerp( _signedWallrunBlend, Wallrun.IsActive ? Wallrun.WallSide : 0f, blendStep, true );
		SyncParkourState();
	}

	internal void RecordJetUse()
	{
		_jetUsedThisAirtime = true;
		_freefallDownTime = 0f;
	}

	void ResetFreefallAudioGate()
	{
		_jetUsedThisAirtime = false;
		_freefallPlayed = false;
		_freefallDownTime = 0f;
	}

	void UpdateFreefallAudioGate( bool grounded, float dt )
	{
		if ( grounded ) { ResetFreefallAudioGate(); return; }
		if ( _jetUsedThisAirtime || _freefallPlayed || Parkour is not { IsValid: true, Equipped: true }
			|| Application.IsHeadless || Application.IsDedicatedServer || Controller.IsSwimming ) return;
		if ( Wallrun.IsActive || Mantle.IsActive || IsZiplining || Controller.Body.Velocity.z >= 0f )
		{
			_freefallDownTime = 0f;
			return;
		}
		_freefallDownTime += MathF.Max( 0f, dt );
		var clearToHeight = false;
		if ( _freefallDownTime <= PilotParkourRules.FreefallSoundAutoplay )
		{
			var floor = TracePilotHull( WorldPosition, WorldPosition - Vector3.Up * PilotParkourRules.FreefallSoundHeight );
			clearToHeight = !floor.StartedSolid && !floor.Hit;
		}
		if ( PilotParkourRules.ShouldPlayFreefallSound( _jetUsedThisAirtime, _freefallPlayed, _freefallDownTime, clearToHeight ) )
			_freefallPlayed = Parkour.PlayFreefallJetSound();
	}

	internal void SyncParkourState()
	{
		if ( !Parkour.IsValid() || !Controller.IsValid() || IsProxy ) return;
		var flatSpeed = Controller.Body.IsValid() ? Controller.Body.Velocity.WithZ( 0 ).Length : 0f;
		Parkour.IsWallrunning = Wallrun.IsActive;
		Parkour.WallSide = Wallrun.IsActive ? (int)MathF.Round( Wallrun.WallSide ) : 0;
		Parkour.LastWallSide = _lastWallSide;
		Parkour.WallNormal = Wallrun.IsActive ? Wallrun.WallNormal : Mantle.IsActive ? Mantle.WallNormal : Vector3.Zero;
		Parkour.IsSliding = Slide.IsActive;
		Parkour.SlideBlend = Slide.Blend;
		Parkour.SlideDirection = Slide.Direction;
		Parkour.IsMantling = Mantle.IsActive;
		Parkour.MantleProgress = Mantle.Progress;
		Parkour.IsLedgeHanging = Mantle.IsLedgeHang;
		Parkour.IsZiplining = IsZiplining;
		Parkour.IsSprinting = _wantsSprint && Controller.IsOnGround && flatSpeed > Settings.WalkSpeed + 15f;
		Parkour.DuckFraction = _duckView.Fraction;
		Parkour.WallrunBlend = _wallrunBlend;
		Parkour.SignedWallrunBlend = _signedWallrunBlend;
	}

	internal Vector3 ProjectToGroundPlane( Vector3 velocity )
	{
		if ( Controller.GroundIsDynamic ) return velocity + Controller.GroundVelocity;
		return PilotParkourRules.ProjectVelocityToGroundPlane( velocity, Controller.GroundNormal ) + Controller.GroundVelocity;
	}

	internal Vector3 UnprojectFromGroundPlane( Vector3 relativeVelocity )
	{
		if ( !Controller.IsOnGround || Controller.GroundIsDynamic ) return relativeVelocity;
		return PilotParkourRules.UnprojectVelocityFromGroundPlane( relativeVelocity, Controller.GroundNormal );
	}

	void StepGroundVelocity( Rigidbody body, float dt )
	{
		var relative = UnprojectFromGroundPlane( body.Velocity - Controller.GroundVelocity );
		var next = PilotParkourRules.StepGroundVelocity( relative, Controller.WishVelocity, GroundAccel, GroundDecel, dt );
		body.Velocity = ProjectToGroundPlane( next );
	}

	void ExecuteWallkick( float dt = 0f )
	{
		var settings = Settings;
		var stepDt = dt > 0f ? dt : Math.Clamp( Time.Delta, 0.0001f, MaxMotionSubstepSeconds );
		var wallNormal = Wallrun.WallNormal;
		var kickSide = (int)MathF.Round( Wallrun.WallSide );
		if ( kickSide != 0 ) _lastWallSide = kickSide;
		if ( Parkour.IsValid() && !IsProxy ) Parkour.LastWallSide = _lastWallSide;
		RecordPreviousWall( wallNormal );
		Wallrun.End( this );
		_doubleJumpsRemaining = 1;
		_canCoyoteJump = false;
		_wallRepelUntil = settings.WallrunRepelTime;
		var kickBaseVelocity = PilotParkourRules.StripOutwardWallVelocity( Controller.Body.Velocity, wallNormal );
		kickBaseVelocity.z -= settings.Gravity * stepDt * 0.5f;
		ApplyPilotJump( PilotParkourRules.ComputeWallkickVelocity(
			kickBaseVelocity, wallNormal, _wishDir, Controller.EyeTransform.Forward, settings ), 0.16f, stepDt );
		Parkour?.NotifyJump( false, wallkick: true );
		SyncParkourState();
	}

	internal bool IsWallrunBlockedByWalkOff =>
		(Time.NowDouble - _lastWalkOffTime) < PilotParkourRules.WalkOffWallrunBlockTime;

	internal void OnSlideStarted() => _duckState.OnSlideStarted();

	internal void OnWallAttached()
	{
		_doubleJumpsRemaining = 1;
		_canCoyoteJump = false;
		RecordJetUse();
		Parkour?.StopFreefallJetSound();
	}

	internal void OnMantleStarted()
	{
		_jumpBuffered = false;
		_canCoyoteJump = false;
		_engineGroundJumpFired = false;
		Parkour?.StopWallrunJetSound();
		Parkour?.StopFreefallJetSound();
	}

	internal void OnMantleCompleted()
	{
		_doubleJumpsRemaining = 1;
		_hasPreviousWall = false;
	}

	internal void ResetAirJumpAfterVault() => _doubleJumpsRemaining = 1;
	internal void ClearDuckBuffer() => _duckBuffered = false;
	internal void SetWallRepel( float seconds ) => _wallRepelUntil = seconds;

	internal bool IsSameWallBlocked( Vector3 normal ) =>
		PilotParkourRules.IsSameWallBlocked(
			_hasPreviousWall, _prevWallNormal, _prevWallPos, normal, WorldPosition, Settings,
			sameWallRepelActive: _wallRepelUntil > 0f );

	internal void RecordPreviousWall( Vector3 normal )
	{
		_hasPreviousWall = true;
		_prevWallNormal = normal;
		_prevWallPos = WorldPosition;
	}

	internal void ConsumeJumpBuffer()
	{
		_jumpBuffered = false;
		_sinceJumpPressed = 10f;
	}

	internal Vector3 EyeForwardFlat()
	{
		var fwd = Controller.EyeTransform.Forward.WithZ( 0 );
		return fwd.LengthSquared > 0.0001f ? fwd.Normal : WorldRotation.Forward.WithZ( 0 ).Normal;
	}

	// -- Collision traces -----------------------------------------------------------------------------------------------

	internal SceneTraceResult TraceWallRay( Vector3 start, Vector3 end ) =>
		R2CollisionQueries.WallRay( Scene, GameObject, start, end );

	internal SceneTraceResult TraceWallSphere( Vector3 start, Vector3 end, float radius ) =>
		R2CollisionQueries.WallSphere( Scene, GameObject, radius, start, end );

	internal SceneTraceResult TraceWallBox( Vector3 start, Vector3 end, float halfWidth, float halfHeight )
	{
		var box = new BBox( new Vector3( -halfWidth, -halfWidth, -halfHeight ), new Vector3( halfWidth, halfWidth, halfHeight ) );
		return R2CollisionQueries.WallBox( Scene, GameObject, box, start, end );
	}

	internal SceneTraceResult TracePilotHull( Vector3 start, Vector3 end ) =>
		TraceBoxHull( start, end, PilotHullHalfWidth, Math.Clamp( Controller.CurrentHeight - 2f, 28f, 96f ) );

	internal SceneTraceResult TracePhysicalHull( Vector3 start, Vector3 end ) =>
		TraceBoxHull( start, end, BodyHalfWidth, Math.Clamp( Controller.CurrentHeight, 28f, 96f ) );

	internal SceneTraceResult TraceStaticMoveHull( Vector3 start, Vector3 end, bool includeGroundClearance )
	{
		var height = Math.Clamp( Controller.CurrentHeight, 28f, 96f );
		var minZ = includeGroundClearance ? PilotStaticMoveRules.GroundClearance : 0f;
		var box = new BBox( new Vector3( -BodyHalfWidth, -BodyHalfWidth, minZ ), new Vector3( BodyHalfWidth, BodyHalfWidth, height ) );
		return R2CollisionQueries.HullBox( Scene, GameObject, box, start, end );
	}

	SceneTraceResult TraceBoxHull( Vector3 start, Vector3 end, float halfWidth, float height )
	{
		var box = new BBox( new Vector3( -halfWidth, -halfWidth, 0f ), new Vector3( halfWidth, halfWidth, height ) );
		return R2CollisionQueries.HullBox( Scene, GameObject, box, start, end );
	}

	internal static bool IsRunnableWallHit( in SceneTraceResult hit ) => R2CollisionQueries.IsRunnableWallHit( hit );
	internal static bool IsNoClimb( in SceneTraceResult hit ) => R2CollisionQueries.IsNoWallrun( hit );

	// -- Jump steering and window hint ----------------------------------------------------------------------------------

	int ReadJumpSteeringButtons()
	{
		if ( !Controller.IsValid() || !Controller.UseInputControls ) return 0;
		return (Input.Down( "forward" ) ? PilotJumpSteeringRules.Forward : 0)
			| (Input.Down( "backward" ) ? PilotJumpSteeringRules.Backward : 0)
			| (Input.Down( "left" ) ? PilotJumpSteeringRules.Left : 0)
			| (Input.Down( "right" ) ? PilotJumpSteeringRules.Right : 0);
	}

	internal void ResetJumpSteering()
	{
		_jumpSteeringTime = double.NegativeInfinity;
		_jumpSteeringButtons = ReadJumpSteeringButtons();
		_jumpSteeringPendingPress = false;
		_jumpSteeringStepPress = false;
	}

	internal void CaptureJumpSteeringInput()
	{
		if ( IsProxy ) return;
		var buttons = ReadJumpSteeringButtons();
		_jumpSteeringPendingPress |= PilotJumpSteeringRules.PressedDirections( buttons, _jumpSteeringButtons ) != 0;
		_jumpSteeringButtons = buttons;
	}

	internal void BeginJumpSteeringStep()
	{
		CaptureJumpSteeringInput();
		_jumpSteeringStepPress = _jumpSteeringPendingPress;
		_jumpSteeringPendingPress = false;
	}

	internal void RecordJumpForSteering() => _jumpSteeringTime = Time.NowDouble;

	internal Vector3 ApplyJumpSteering( Vector3 velocity )
	{
		var pressed = _jumpSteeringStepPress;
		_jumpSteeringStepPress = false;
		if ( !pressed || IsProxy || !Controller.IsValid() || !Controller.UseInputControls ) return velocity;
		var elapsed = (float)(Time.NowDouble - _jumpSteeringTime);
		var wish = PilotJumpSteeringRules.DigitalWish( _jumpSteeringButtons, Controller.EyeTransform.Rotation );
		return PilotJumpSteeringRules.Redirect( velocity, wish, elapsed, Settings.SprintSpeed, true );
	}

	/// <summary>Probes for a passable window opening ahead on jump dispatch and applies bounded velocity assistance.</summary>
	internal Vector3 ApplyWindowHint( Vector3 velocity )
	{
		if ( IsProxy || !Controller.IsValid() || !Controller.UseInputControls ) return velocity;
		var eyeFlat = EyeForwardFlat();
		var flatVel = velocity.WithZ( 0f );
		var horzSpeed = flatVel.Length;
		var probeDir = horzSpeed >= PilotWindowHintRules.MinHorzVel ? flatVel / horzSpeed : eyeFlat;
		if ( probeDir.LengthSquared < 0.5f ) return velocity;

		var probeDist = Math.Clamp( MathF.Max( horzSpeed, PilotWindowHintRules.MinHorzVel )
			* PilotWindowHintRules.LookaheadTime, 64f, PilotWindowHintRules.MaxProbeDistance );
		var origin = WorldPosition;
		var probeStart = origin + Vector3.Up * 36f;
		var frameHit = TraceWallRay( probeStart, probeStart + probeDir * probeDist );
		if ( !frameHit.Hit || frameHit.StartedSolid || MathF.Abs( frameHit.Normal.z ) > 0.35f )
			return velocity;

		var wallNormal = frameHit.Normal.WithZ( 0f );
		if ( wallNormal.LengthSquared < 0.25f ) return velocity;
		wallNormal = wallNormal.Normal;
		var wallRight = Vector3.Cross( Vector3.Up, wallNormal ).Normal;

		ReadOnlySpan<float> zOffsets = [20f, 36f, -16f, 0f];
		ReadOnlySpan<float> sideOffsets = [0f, 18f, -18f];
		foreach ( var dz in zOffsets )
		{
			foreach ( var ds in sideOffsets )
			{
				if ( dz == 0f && ds == 0f ) continue;
				var candidateOrigin = new Vector3(
					frameHit.HitPosition.x + wallRight.x * ds + wallNormal.x * (BodyHalfWidth + 4f),
					frameHit.HitPosition.y + wallRight.y * ds + wallNormal.y * (BodyHalfWidth + 4f),
					frameHit.HitPosition.z - 36f + dz );
				var throughTarget = candidateOrigin - wallNormal * (BodyHalfWidth * 2f + 28f);
				var passTrace = TracePilotHull( candidateOrigin, throughTarget );
				if ( passTrace.StartedSolid || passTrace.Hit ) continue;

				// Confirm both a sill below and a lintel above frame the opening.
				var midPass = (candidateOrigin + throughTarget) * 0.5f;
				var hasSill = TraceWallRay( midPass + Vector3.Up * 8f, midPass - Vector3.Up * 28f ).Hit;
				var hasLintel = TraceWallRay( midPass + Vector3.Up * (Settings.CrouchHeight + 4f), midPass + Vector3.Up * (Settings.StandHeight + 28f) ).Hit;
				if ( !hasSill || !hasLintel ) continue;

				if ( PilotWindowHintRules.TryComputeAdjustedVelocity(
					origin, velocity, throughTarget, eyeFlat, Settings.Gravity, out var adjusted ) )
					return adjusted;
			}
		}

		return velocity;
	}
}

/// <summary>
/// TryPlayerMove-style static convex hull sweep-and-slide. Resolves world brush sliding geometrically without
/// bounce or seam snag, and yields to the host physics body whenever a dynamic obstacle lies along the sweep.
/// </summary>
internal sealed class PilotStaticMoveController
{
	const float DynamicCheckPadding = 2f;

	bool _hasStaticMove;
	Vector3 _startPos;
	Vector3 _targetPos;
	Vector3 _targetVel;
	bool _hasAirWallHit;
	SceneTraceResult _airWallHit;

	internal bool LastStepUsedStaticMove { get; private set; }

	internal void Reset()
	{
		_hasStaticMove = false;
		LastStepUsedStaticMove = false;
		_hasAirWallHit = false;
		_airWallHit = default;
	}

	internal bool TryConsumeAirWallHit( out SceneTraceResult hit )
	{
		if ( !_hasAirWallHit )
		{
			hit = default;
			return false;
		}
		hit = _airWallHit;
		_hasAirWallHit = false;
		_airWallHit = default;
		return true;
	}

	internal void Prepare( PilotMoveMode host, float dt )
	{
		_hasStaticMove = false;
		_hasAirWallHit = false;
		_airWallHit = default;

		var controller = host.Controller;
		var body = controller.Body;
		if ( host.IsProxy || !body.IsValid() || !body.MotionEnabled || body.Gravity || dt <= 0f )
			return;
		if ( host.Mantle.IsActive || host.IsZiplining )
			return;
		if ( controller.IsOnGround && controller.GroundIsDynamic )
			return;

		var startPos = body.WorldPosition;
		var vel = body.Velocity;
		if ( !vel.IsFinite || vel.LengthSquared < 0.0001f )
			return;

		var grounded = controller.IsOnGround && !host.Wallrun.IsActive;
		var groundNormal = controller.GroundNormal;
		var pos = startPos;
		var primalVel = vel;
		var timeLeft = MathF.Min( dt, 0.05f );
		Span<Vector3> planes = stackalloc Vector3[PilotStaticMoveRules.MaxClipPlanes];
		var planeCount = 0;
		var movedFraction = 0f;

		for ( var bump = 0; bump < PilotStaticMoveRules.MaxBumps; bump++ )
		{
			if ( vel.LengthSquared < 0.0001f || timeLeft <= 0.00001f )
				break;

			var end = pos + vel * timeLeft;
			if ( HasDynamicObstacle( host, pos, end ) )
				return;

			var hit = host.TraceStaticMoveHull( pos, end, includeGroundClearance: grounded );
			if ( hit.StartedSolid )
			{
				var nudge = hit.Normal.LengthSquared > 0.25f
					? hit.Normal.Normal * PilotStaticMoveRules.SolidNudgeDistance
					: Vector3.Up * PilotStaticMoveRules.SolidNudgeDistance;
				var retry = host.TraceStaticMoveHull( pos + nudge, end + nudge, includeGroundClearance: grounded );
				if ( retry.StartedSolid )
					return;
				pos += nudge;
				end += nudge;
				hit = retry;
			}

			if ( hit.Hit && !IsStaticSurface( hit ) )
				return;

			movedFraction += hit.Fraction;
			if ( hit.Fraction > 0f )
			{
				pos = hit.EndPosition;
				planeCount = 0;
			}

			if ( !hit.Hit )
				break;

			if ( !grounded && !host.Wallrun.IsActive && !_hasAirWallHit && PilotMoveMode.IsRunnableWallHit( hit ) )
			{
				_hasAirWallHit = true;
				_airWallHit = hit;
			}

			var impactNormal = PilotStaticMoveRules.NormalizeImpactNormal( hit.Normal, groundNormal, grounded );
			var separation = hit.Fraction <= 0f
				? PilotStaticMoveRules.SolidNudgeDistance
				: PilotStaticMoveRules.SurfaceStandoff;
			var separated = pos + impactNormal * separation;
			if ( !host.TraceStaticMoveHull( separated, separated, includeGroundClearance: grounded ).StartedSolid )
				pos = separated;

			timeLeft -= timeLeft * hit.Fraction;

			var duplicate = false;
			for ( var i = 0; i < planeCount; i++ )
			{
				if ( Vector3.Dot( planes[i], impactNormal ) > PilotStaticMoveRules.DuplicatePlaneDot )
				{
					duplicate = true;
					break;
				}
			}

			if ( !duplicate )
			{
				if ( planeCount >= PilotStaticMoveRules.MaxClipPlanes )
				{
					vel = Vector3.Zero;
					break;
				}
				planes[planeCount++] = impactNormal;
			}

			vel = PilotStaticMoveRules.SolveSlideVelocity( primalVel, vel, planes[..planeCount] );
			if ( vel.LengthSquared < 0.0001f )
				break;
		}

		if ( movedFraction <= 0f )
			vel = Vector3.Zero;

		if ( HasDynamicObstacle( host, startPos, pos ) )
			return;

		_hasStaticMove = true;
		_startPos = startPos;
		_targetPos = pos;
		_targetVel = vel;
	}

	internal void Finish( PilotMoveMode host )
	{
		LastStepUsedStaticMove = false;
		if ( !_hasStaticMove ) return;
		_hasStaticMove = false;

		var body = host.Controller.Body;
		if ( !body.IsValid() || !body.MotionEnabled ) return;
		if ( HasDynamicObstacle( host, _startPos, body.WorldPosition ) || HasDynamicObstacle( host, _startPos, _targetPos ) )
			return;

		body.WorldPosition = _targetPos;
		host.WorldPosition = _targetPos;
		body.Velocity = _targetVel;
		LastStepUsedStaticMove = true;
	}

	static bool IsStaticSurface( in SceneTraceResult hit )
	{
		var body = hit.Body;
		return body is { IsValid: true, BodyType: PhysicsBodyType.Static } && body.Velocity.LengthSquared < 0.01f;
	}

	static bool HasDynamicObstacle( PilotMoveMode host, Vector3 from, Vector3 to )
	{
		var half = host.BodyHalfWidth + DynamicCheckPadding;
		var height = Math.Clamp( host.Controller.CurrentHeight, 28f, 96f );
		var box = new BBox( new Vector3( -half, -half, -DynamicCheckPadding ), new Vector3( half, half, height + DynamicCheckPadding ) );
		var query = R2CollisionQueries.Filter( host.Scene.Trace.Box( box, from, to ), host.GameObject );
		foreach ( var hit in query.RunAll() )
		{
			if ( !hit.Hit ) continue;
			if ( !IsStaticSurface( hit ) )
				return true;
		}
		return false;
	}
}

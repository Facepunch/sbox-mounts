using Sandbox.Movement;

namespace BlackOps2;

enum Stance { Standing, Crouched, Prone, Diving, Down }

/// <summary>Moves a player like the game does. Swimming, climbing, sitting and flying go before it.</summary>
[Hide]
public sealed partial class SoldierMove : MoveModeWalk
{
	// Speeds are in inches per second and heights in inches, like in the game
	const float Speed = 190, BackScale = 0.7f, StrafeScale = 0.8f, CrouchScale = 0.65f, ProneScale = 0.15f, DownScale = 0.2f, AimScale = 0.4f;
	const float SprintScale = 1.5f, SprintStrafeScale = 0.667f, SprintTime = 4, LeastSprint = 1;
	const float JumpHeight = 39, LandScale = 0.65f, LandTime = 0.5f;
	const float CrouchHeight = 50, ProneHeight = 30;
	const float GroundFriction = 5.5f, SlideFriction = 3, GooFriction = 0.6f;
	const float DiveSpeed = 320, DiveRise = 190, LeastTimeInAir = 0.15f, LongestSlide = 0.9f, SlideEnd = 40, DivePause = 0.25f, LeastDiveSpeed = 200;
	/// <summary>How long to hold the crouch key to lie down.</summary>
	const float ProneHold = 0.25f;
	/// <summary>Running over bumps lifts the feet for a moment, which shouldn't get in the way.</summary>
	const float BumpTime = 0.15f;

	internal Stance Stance { get; private set; }
	internal bool IsSprinting { get; private set; }
	internal bool IsDiving => Stance == Stance.Diving;

	(float JumpSpeed, float DuckedHeight, string DuckButton)? _before;
	float _breath = SprintTime;
	bool _wantsSprint, _crouchHeld, _standNext, _sliding, _jumped;
	TimeSince _sinceCrouch, _sinceDive, _sinceSlide, _sinceLand = 10;
	TimeUntil _canMove;

	bool OnGround => Controller.IsOnGround || Controller.TimeSinceGrounded < BumpTime && !_jumped;
	bool IsTireless => ZombiesMode.Has( Controller, Perk.StaminUp );
	string CrouchButton => _before?.DuckButton is { Length: > 0 } button ? button : "duck";
	Gun Gun => Controller.GetComponent<BaseInventoryComponent>()?.ActiveItem as Gun;

	protected override void OnAwake()
	{
		base.OnAwake();
		Friction = GroundFriction;
		// The game lets players steer through the air a little, whichever way they already go
		AirAcceleration = 1;
		AirSpeedCap = Speed;
		EnableBunnyHopping = false;
	}

	public override int Score( PlayerController controller ) => MovementSystem.IsOn ? 1 : -1000;

	public override void OnModeBegin()
	{
		base.OnModeBegin();
		_before = (Controller.JumpSpeed, Controller.DuckedHeight, Controller.DuckButton);
		// The controller crouches for as long as its key is held, but here a tap is enough
		if ( !IsProxy ) Controller.DuckButton = "";
		_wantsSprint = _crouchHeld = IsSprinting = false;
		_eyes = Controller.EyeTransform.Position.z - Controller.WorldPosition.z;
		Show( Controller.IsDucking ? Stance.Crouched : Stance.Standing );
	}

	public override void OnModeEnd( MoveMode next )
	{
		base.OnModeEnd( next );
		StopSlide();
		IsSprinting = false;
		Stance = Stance.Standing;
		ResetBody();
		if ( _before is not { } before || !Controller.IsValid() ) return;
		Controller.JumpSpeed = before.JumpSpeed;
		Controller.DuckedHeight = before.DuckedHeight;
		if ( !IsProxy ) Controller.DuckButton = before.DuckButton;
		_before = null;
	}

	/// <summary>Take on the shape of a stance.</summary>
	internal void Show( Stance stance )
	{
		Stance = stance;
		if ( Controller.Mode != this ) return;
		if ( stance != Stance.Standing ) Controller.DuckedHeight = HeightOf( stance );
		// Not with UpdateDucking, which lifts the feet of those in the air
		if ( !IsProxy ) Controller.IsDucking = stance != Stance.Standing;
	}

	float HeightOf( Stance stance ) => stance switch { Stance.Standing => Controller.BodyHeight, Stance.Crouched => CrouchHeight, _ => ProneHeight };

	bool Change( Stance stance )
	{
		if ( stance == Stance ) return true;
		if ( HeightOf( stance ) > Controller.CurrentHeight && !Fits( HeightOf( stance ) ) ) return false;
		Show( stance );
		MovementSystem.Share( Controller, (int)stance );
		return true;
	}

	bool Fits( float height )
	{
		float scale = MathF.Abs( Controller.WorldTransform.UniformScale ), side = Controller.BodyRadius * 0.45f;
		// From where the head is now, as the feet may be touching a slope
		var box = new BBox( new Vector3( -side, -side, Controller.CurrentHeight - 1 ) * scale, new Vector3( side, side, height ) * scale );
		var hit = Scene.Trace.Box( box, Controller.WorldPosition, Controller.WorldPosition ).IgnoreGameObjectHierarchy( Controller.GameObject ).WithCollisionRules( Controller.Tags ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	float JumpSpeed
	{
		get
		{
			float gravity = MathF.Abs( Scene.PhysicsWorld.Gravity.z );
			// Gravity already takes half a step off the jump before it starts
			return MathF.Sqrt( 2 * gravity * JumpHeight ) + gravity * Time.Delta / 2;
		}
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		input = input.ClampLength( 1 );
		var facing = Rotation.FromYaw( eyes.Yaw() );
		var gun = Gun;
		bool canJump = Stance == Stance.Standing;

		if ( Climb() || TryClimb( facing, input ) )
		{
			Controller.JumpSpeed = 0;
			return Vector3.Zero;
		}
		var slope = FindSlope();
		SlideDown( slope is not null );
		if ( ZombiesMode.IsDown( Controller ) ) StayDown();
		else if ( Stance == Stance.Down ) StandUp();
		else if ( IsDiving ) ContinueDive();
		else
		{
			ReadStance( facing, gun );
			ReadSprint( input, gun );
			if ( Stance == Stance.Prone && (slope is not null || ZombiesMode.MustGetUp( Controller.WorldPosition )) ) Change( Stance.Crouched );
		}
		// Only from standing: otherwise the same key just gets the player up
		Controller.JumpSpeed = canJump && Stance == Stance.Standing ? JumpSpeed : 0;
		Friction = IsDiving ? SlideFriction : GroundFriction;
		// The Sliquifier's goo is as slippery for players
		if ( Controller.IsOnGround && SpecialField.IsSlippery( Scene, Controller.WorldPosition ) ) Friction = GooFriction;
		if ( slope is { } down )
		{
			Friction = SlopeFriction;
			GroundAcceleration = SlopeAcceleration;
			IsSprinting = false;
			return (down * SlopeSpeed + facing.Left * input.y * SlopeSteer).WithZ( 0 );
		}
		if ( ZombiesMode.IsSitting( Controller ) || ZombiesMode.IsAboard( Controller ) ) return Vector3.Zero;
		Float();
		if ( IsDiving || _canMove > 0 || Stance == Stance.Down && ZombiesMode.IsBusy( Controller ) ) return Vector3.Zero;

		float speed = Speed * (gun?.Kind?.Weapon.MoveScale ?? 1);
		speed *= Stance switch { Stance.Crouched => CrouchScale, Stance.Prone => ProneScale, Stance.Down => DownScale, _ => 1 };
		if ( IsTireless ) speed *= Perks.StaminUpSpeed;
		if ( IsSprinting ) speed *= SprintScale;
		else if ( gun is { IsAiming: true } ) speed *= AimScale * (gun.Kind?.Weapon.AimMoveScale ?? 1);
		// A jump costs some speed
		if ( Controller.IsOnGround && _sinceLand < LandTime ) speed *= MathX.Lerp( LandScale, 1, _sinceLand / LandTime );
		// Slow walkers still speed up at least this well, or friction would hold them back
		GroundAcceleration = (Stance switch { Stance.Standing => 9, Stance.Crouched => 12, _ => 19 }) * MathF.Max( 1, StopSpeed / MathF.Max( speed * input.Length, 1 ) );
		return facing * new Vector3( input.x < 0 ? input.x * BackScale : input.x, input.y * (IsSprinting ? SprintStrafeScale : StrafeScale), 0 ) * speed;
	}

	const float RiseSpeed = 170, SinkSpeed = 45, RiseLength = 0.9f;
	TimeSince _sinceGround = 0;

	/// <summary>The dead weigh nothing: they rise for a moment and sink slowly for as long as they hold the key.</summary>
	void Float()
	{
		if ( Controller.IsOnGround ) _sinceGround = 0;
		else if ( ZombiesMode.IsGhost( Controller ) && Input.Down( "jump" ) && Controller.Body.IsValid() )
			Controller.Body.Velocity = Controller.Body.Velocity.WithZ( MathF.Max( Controller.Body.Velocity.z, _sinceGround < RiseLength ? RiseSpeed : -SinkSpeed ) );
	}

	/// <summary>Someone who is down can only crawl, until they get help.</summary>
	void StayDown()
	{
		if ( Stance == Stance.Down ) return;
		StopSlide();
		IsSprinting = _crouchHeld = _sliding = false;
		Change( Stance.Down );
		_canMove = FallTime;
	}

	void StandUp()
	{
		// Where there's no room for it
		if ( !Change( Stance.Standing ) && !Change( Stance.Crouched ) ) Change( Stance.Prone );
		_canMove = RiseTime;
	}

	const float FallTime = 1, RiseTime = 0.6f;

	void ReadStance( Rotation facing, Gun gun )
	{
		if ( Input.Pressed( "jump" ) && Stance != Stance.Standing )
		{
			_crouchHeld = false;
			Change( Stance.Standing );
			return;
		}
		if ( ZombiesMode.Restricts )
		{
			ReadClassicStance( facing, gun );
			return;
		}
		if ( Input.Pressed( CrouchButton ) )
		{
			if ( IsSprinting && OnGround && Controller.Velocity.WithZ( 0 ).Length > LeastDiveSpeed )
			{
				Dive( facing, gun );
				return;
			}
			_sinceCrouch = 0;
			_standNext = Stance == Stance.Crouched;
			// Whoever gets up from the ground with this key shouldn't lie down again
			_crouchHeld = Stance != Stance.Prone;
			Change( Stance.Crouched );
		}
		if ( !_crouchHeld ) return;
		if ( !Input.Down( CrouchButton ) )
		{
			_crouchHeld = false;
			if ( _standNext ) Change( Stance.Standing );
		}
		else if ( _sinceCrouch > ProneHold && OnGround )
		{
			_crouchHeld = false;
			Change( Stance.Prone );
		}
	}

	/// <summary>The game has a key to crouch and another one to lie down, and either makes someone who sprints dive.</summary>
	void ReadClassicStance( Rotation facing, Gun gun )
	{
		bool crouches = ZombiesMode.Current.TakeCrouch(), lies = Input.Pressed( CrouchButton );
		_crouchHeld = false;
		if ( !crouches && !lies ) return;
		if ( IsSprinting && OnGround && Controller.Velocity.WithZ( 0 ).Length > LeastDiveSpeed )
		{
			Dive( facing, gun );
			return;
		}
		var wanted = crouches ? Stance.Crouched : Stance.Prone;
		if ( wanted == Stance.Prone && !OnGround ) return;
		Change( Stance == wanted ? Stance.Standing : wanted );
	}

	void ReadSprint( Vector3 input, Gun gun )
	{
		bool forward = input.x > 0.5f && input.x >= MathF.Abs( input.y ) - 0.01f;
		bool busy = ZombiesMode.IsBusy( Controller ) && !HandsView.IsCalm( Controller ) || Input.Down( "attack1" ) || Input.Down( "attack2" ) || Input.Pressed( "reload" );
		if ( IsSprinting )
		{
			if ( !MovementSystem.UnlimitedSprint ) _breath -= Time.Delta / MathF.Max( (gun?.Kind?.Weapon.SprintTimeScale ?? 1) * (IsTireless ? Perks.StaminUpBreath : 1), 0.1f );
			if ( forward && !busy && _breath > 0 && Stance == Stance.Standing ) return;
			IsSprinting = false;
			_breath = MathF.Max( _breath, 0 );
			return;
		}
		_breath = MathF.Min( _breath + Time.Delta, SprintTime );
		if ( Input.Pressed( Controller.AltMoveButton ) ) _wantsSprint = true;
		else if ( !Input.Down( Controller.AltMoveButton ) ) _wantsSprint = false;
		if ( !_wantsSprint || !forward || busy || !OnGround || _canMove > 0 || !MovementSystem.UnlimitedSprint && _breath < LeastSprint ) return;
		// One press is one sprint
		_wantsSprint = false;
		if ( !Change( Stance.Standing ) ) return;
		_crouchHeld = false;
		IsSprinting = true;
		gun?.StopReload();
		Hear( "fly_gear_sprint_" );
	}

	void Dive( Rotation facing, Gun gun )
	{
		IsSprinting = _crouchHeld = _sliding = false;
		_sinceDive = 0;
		_diveTop = Controller.WorldPosition.z;
		gun?.StopReload();
		var body = Controller.Body;
		var velocity = (body.Velocity - Controller.GroundVelocity).WithZ( 0 );
		var direction = velocity.IsNearlyZero( 1 ) ? facing.Forward : velocity.Normal;
		body.Velocity = Controller.GroundVelocity + direction * MathF.Max( DiveSpeed, velocity.Length ) + Vector3.Up * DiveRise;
		Change( Stance.Diving );
		Controller.PreventGrounding( LeastTimeInAir );
		Hear( "fly_dtp_launch_" );
	}

	/// <summary>A dive on flat ground goes up about half of this.</summary>
	const float LeastFlop = 45;
	float _diveTop;

	void ContinueDive()
	{
		_diveTop = MathF.Max( _diveTop, Controller.WorldPosition.z );
		if ( !Controller.IsOnGround || _sinceDive < LeastTimeInAir ) return;
		if ( !_sliding )
		{
			_sliding = true;
			_sinceSlide = 0;
			if ( _diveTop - Controller.WorldPosition.z > LeastFlop && ZombiesMode.Has( Controller, Perk.Flopper ) ) ZombiesMode.Flop( Controller );
			StartSlide();
		}
		if ( _sinceSlide < LongestSlide && Controller.Velocity.WithZ( 0 ).Length > SlideEnd ) return;
		StopSlide();
		Change( Stance.Prone );
		_canMove = DivePause;
	}

	public override void OnJump()
	{
		base.OnJump();
		_jumped = true;
	}

	public override void PostPhysicsStep()
	{
		base.PostPhysicsStep();
		if ( IsProxy || !_jumped || !Controller.IsOnGround || Controller.TimeSinceUngrounded < 0.05f ) return;
		_jumped = false;
		_sinceLand = 0;
	}
}

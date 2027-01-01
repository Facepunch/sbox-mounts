using Sandbox.Movement;

namespace IWEngine.WorldAtWar;

/// <summary>Moves a player as fast as the game does. Swimming, climbing, sitting and flying go before it.</summary>
[Hide]
public sealed partial class SprintMove : MoveModeWalk
{
	// Speeds are in inches per second, like in the game
	internal const float Speed = 190, BackScale = 0.7f, StrafeScale = 0.8f, CrouchScale = 0.65f, ProneScale = 0.15f, AimScale = 0.4f;
	const float SprintScale = 1.5f, SprintStrafeScale = 0.667f, SprintTime = 4, LeastSprint = 1;
	const float GroundFriction = 5.5f;
	/// <summary>How far the view goes to the side and up with each step of a sprint, by the speed. Chosen by eye.</summary>
	const float SwaySide = 0.008f, SwayUp = 0.006f, MostSway = 8, SwaySpeed = 6;
	/// <summary>How far one goes with both feet.</summary>
	internal const float StrideLength = 150;
	/// <summary>Running over bumps lifts the feet for a moment, which shouldn't get in the way.</summary>
	const float BumpTime = 0.15f;
	const string Gasp = "sprint_gasp";

	internal bool IsSprinting { get; private set; }
	/// <summary>Whether it's what moves the player right now.</summary>
	internal bool IsUsed => Controller.IsValid() && Controller.Mode == this;
	/// <summary>How far along the player is with a pair of steps, from 0 to 1.</summary>
	internal float Stride { get; private set; }

	float _breath = SprintTime, _sway;
	bool _wantsSprint;

	bool OnGround => Controller.IsOnGround || Controller.TimeSinceGrounded < BumpTime;
	Held Held => Controller.GetComponent<BaseInventoryComponent>()?.ActiveItem as Held;

	/// <summary>How a player sprints, or null when that isn't up to the game.</summary>
	internal static SprintMove Of( PlayerController player ) => player.IsValid() && player.GetComponent<SprintMove>() is { IsUsed: true } move ? move : null;

	protected override void OnAwake()
	{
		base.OnAwake();
		Friction = GroundFriction;
		AirAcceleration = 1;
		AirSpeedCap = Speed;
		EnableBunnyHopping = false;
	}

	public override int Score( PlayerController controller ) => SprintSystem.IsOn ? 2 : -1000;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		input = input.ClampLength( 1 );
		var held = Held;
		bool canJump = Stance == Stance.Standing;
		if ( ZombiesMode.IsDown( Controller ) ) StayDown();
		// Not with the keys as well: the rounds hold the one to crouch for someone who is down
		else if ( Stance == Stance.Down ) StandUp();
		else
		{
			ReadStance();
			ReadSprint( input, held );
		}
		// Only from standing: otherwise the same key just gets the player up
		Controller.JumpSpeed = canJump && Stance == Stance.Standing ? _before?.JumpSpeed ?? 0 : 0;
		// The rounds say how fast someone who is down can crawl
		if ( Stance == Stance.Down )
		{
			GroundAcceleration = 19 * MathF.Max( 1, StopSpeed / MathF.Max( Controller.DuckedSpeed * input.Length, 1 ) );
			return Rotation.FromYaw( eyes.Yaw() ) * input * Controller.DuckedSpeed;
		}
		// The arms are for either crawling or shooting
		if ( Stance == Stance.Prone && held is not null && (Input.Down( "attack1" ) || held.IsAimed) ) return Vector3.Zero;

		var weapon = held?.Kind?.Weapon;
		float speed = Speed * (weapon?.MoveScale ?? 1);
		speed *= Stance switch { Stance.Crouched => CrouchScale, Stance.Prone => ProneScale, _ => 1 };
		if ( IsSprinting ) speed *= SprintScale;
		else if ( held is { IsAimed: true } ) speed *= AimScale * (weapon?.AimMoveScale ?? 1);
		// Slow walkers still speed up at least this well, or friction would hold them back
		GroundAcceleration = (Stance switch { Stance.Standing => 9, Stance.Crouched => 12, _ => 19 }) * MathF.Max( 1, StopSpeed / MathF.Max( speed * input.Length, 1 ) );
		return Rotation.FromYaw( eyes.Yaw() ) * new Vector3( input.x < 0 ? input.x * BackScale : input.x, input.y * (IsSprinting ? SprintStrafeScale : StrafeScale), 0 ) * speed;
	}

	void ReadSprint( Vector3 input, Held held )
	{
		bool forward = input.x > 0.5f && input.x >= MathF.Abs( input.y ) - 0.01f;
		bool busy = held is { IsKnifing: true } || Input.Down( "attack1" ) || Input.Down( "attack2" ) || Input.Pressed( "reload" );
		if ( IsSprinting )
		{
			_breath -= Time.Delta / MathF.Max( held?.Kind?.Weapon.SprintTimeScale ?? 1, 0.1f );
			if ( forward && !busy && _breath > 0 && Stance == Stance.Standing ) return;
			IsSprinting = false;
			if ( _breath <= 0 ) (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayFlat( Gasp );
			_breath = MathF.Max( _breath, 0 );
			return;
		}
		_breath = MathF.Min( _breath + Time.Delta, SprintTime );
		if ( Input.Pressed( Controller.AltMoveButton ) ) _wantsSprint = true;
		else if ( !Input.Down( Controller.AltMoveButton ) ) _wantsSprint = false;
		if ( !_wantsSprint || !forward || busy || !OnGround || _breath < LeastSprint ) return;
		// One press is one sprint
		_wantsSprint = false;
		if ( !Change( Stance.Standing ) ) return;
		_crouchHeld = false;
		IsSprinting = true;
		(held as Gun)?.StopReload();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateEyes();
		if ( IsProxy || !Controller.IsValid() ) return;
		float speed = Controller.IsOnGround ? Controller.Velocity.WithZ( 0 ).Length : 0;
		Stride = (Stride + speed * Time.Delta / StrideLength * (IsSprinting ? Held?.Kind?.Weapon.SprintCycle ?? 1 : 1)) % 1;
		HearCrawl( speed * Time.Delta );
		_sway = MathX.Lerp( _sway, IsSprinting ? speed : 0, MathF.Min( 1, Time.Delta * SwaySpeed ) );
	}

	public override Transform CalculateEyeTransform()
	{
		var eye = new Transform( Controller.WorldPosition + Vector3.Up * _eyes * MathF.Abs( Controller.WorldTransform.UniformScale ), Controller.EyeAngles.ToRotation() );
		if ( IsProxy || _sway < 1 || Controller.ThirdPerson ) return eye;
		float turn = Stride * MathF.Tau;
		eye.Position += eye.Rotation.Right * MathF.Sin( turn ) * MathF.Min( _sway * SwaySide, MostSway ) + Vector3.Up * MathF.Cos( turn * 2 ) * MathF.Min( _sway * SwayUp, MostSway );
		return eye;
	}
}

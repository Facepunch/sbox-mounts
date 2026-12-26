using Sandbox.Movement;

namespace ModernWarfareTwo;

/// <summary>Moves a player as fast as the game does. Swimming, climbing, sitting and flying go before it.</summary>
[Hide]
public sealed partial class SoldierMove : MoveModeWalk
{
	// Speeds are in inches per second, like in the game
	internal const float Speed = 190, BackScale = 0.7f, StrafeScale = 0.8f, CrouchScale = 0.65f, ProneScale = 0.15f, AimScale = 0.4f, SprintScale = 1.5f;
	/// <summary>Whoever is faster than this can only be sprinting.</summary>
	internal const float SprintsFrom = Speed * 1.2f;
	/// <summary>How long anyone can sprint, how fast the breath comes back, and how much of it they need to go on.</summary>
	const float SprintTime = 4, BreathBack = 0.6f, LeastBreath = 1;
	const float GroundFriction = 5.5f;
	/// <summary>How far one goes with both feet.</summary>
	internal const float StrideLength = 150;
	/// <summary>Running over bumps lifts the feet for a moment, which shouldn't get in the way.</summary>
	const float BumpTime = 0.15f;

	/// <summary>Whether it's what moves the player right now.</summary>
	internal bool IsUsed => Controller.IsValid() && Controller.Mode == this;
	/// <summary>How far along the player is with a pair of steps, from 0 to 1.</summary>
	internal float Stride { get; private set; }

	/// <summary>Whether the player runs as fast as possible, with the gun down.</summary>
	internal bool IsSprinting { get; private set; }
	float _breath = SprintTime;
	float MostBreath => SprintTime * (Match.Has( Controller, Perks.Marathon ) ? 1000 : 1);

	bool OnGround => Controller.IsOnGround || Controller.TimeSinceGrounded < BumpTime;
	Held Held => Controller.GetComponent<BaseInventoryComponent>()?.ActiveItem as Held;

	/// <summary>How a player sprints, or null when that isn't up to the game.</summary>
	internal static SoldierMove Of( PlayerController player ) => player.IsValid() && player.GetComponent<SoldierMove>() is { IsUsed: true } move ? move : null;

	protected override void OnAwake()
	{
		base.OnAwake();
		Friction = GroundFriction;
		AirAcceleration = 1;
		AirSpeedCap = Speed;
		EnableBunnyHopping = false;
	}

	public override int Score( PlayerController controller ) => SoldierSystem.IsMoving ? 2 : -1000;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		input = input.ClampLength( 1 );
		var held = Held;
		TendClimb( input );
		bool canJump = Stance == Stance.Standing && !IsClimbing && _ledge is null;
		ReadStance();
		// Only from standing: otherwise the same key just gets the player up
		Controller.JumpSpeed = canJump && Stance == Stance.Standing ? _before?.JumpSpeed ?? 0 : 0;
		IsSprinting = !Match.IsFrozen && Sprints( input, held ) || IsClimbing;
		if ( Match.IsFrozen || IsClimbing ) return Vector3.Zero;
		// The arms are for either crawling or shooting
		if ( Stance == Stance.Prone && held is not null && (Input.Down( "attack1" ) || held.IsAimed) ) return Vector3.Zero;

		var weapon = held?.Kind?.Weapon;
		float speed = Speed * (weapon?.MoveScale ?? 1);
		speed *= Stance switch { Stance.Crouched => CrouchScale, Stance.Prone => ProneScale, _ => 1 };
		if ( held is { IsAimed: true } ) speed *= AimScale;
		if ( IsSprinting ) speed *= SprintScale;
		if ( Match.Has( Controller, Perks.Lightweight ) ) speed *= Perks.SpeedMore;
		speed *= Dazes.Speed;
		if ( Controller.IsOnGround ) AirSpeedCap = MathF.Max( Speed, speed );
		// Slow walkers still speed up at least this well, or friction would hold them back
		GroundAcceleration = (Stance switch { Stance.Standing => 9, Stance.Crouched => 12, _ => 19 }) * MathF.Max( 1, StopSpeed / MathF.Max( speed * input.Length, 1 ) );
		return Rotation.FromYaw( eyes.Yaw() ) * new Vector3( input.x < 0 ? input.x * BackScale : input.x, input.y * StrafeScale, 0 ) * speed;
	}

	bool Sprints( Vector3 input, Held held )
	{
		bool wants = Input.Down( "run" ) && input.x > 0.5f && Stance == Stance.Standing && !Input.Down( "attack1" ) && held is not ({ IsAimed: true } or { IsReloading: true } or { IsKnifing: true } or Throwable { IsBusy: true });
		wants &= _breath > (IsSprinting ? 0 : LeastBreath);
		_breath = Math.Clamp( _breath + Time.Delta * (wants ? -1 : BreathBack), 0, MostBreath );
		return wants;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateEyes();
		if ( !Controller.IsValid() ) return;
		float speed = Controller.IsOnGround ? Controller.Velocity.WithZ( 0 ).Length : 0;
		Stride = (Stride + speed * Time.Delta / StrideLength) % 1;
		HearSteps( speed );
	}

	public override Transform CalculateEyeTransform() =>
		new( Controller.WorldPosition + Vector3.Up * _eyes * MathF.Abs( Controller.WorldTransform.UniformScale ), Controller.EyeAngles.ToRotation() );
}

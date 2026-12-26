using Sandbox.Movement;

namespace CallOfDuty;

/// <summary>Moves a player as fast as the game does. Swimming, climbing, sitting and flying go before it.</summary>
[Hide]
public sealed partial class SoldierMove : MoveModeWalk
{
	// Speeds are in inches per second, like in the game
	internal const float Speed = 190, BackScale = 0.7f, StrafeScale = 0.8f, CrouchScale = 0.65f, ProneScale = 0.15f, AimScale = 0.4f, SprintScale = 1.5f;
	const float GroundFriction = 5.5f;
	/// <summary>How far one goes with both feet.</summary>
	internal const float StrideLength = 150;
	/// <summary>Running over bumps lifts the feet for a moment, which shouldn't get in the way.</summary>
	const float BumpTime = 0.15f;

	/// <summary>Whether it's what moves the player right now.</summary>
	internal bool IsUsed => Controller.IsValid() && Controller.Mode == this;
	/// <summary>How far along the player is with a pair of steps, from 0 to 1.</summary>
	internal float Stride { get; private set; }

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
		bool canJump = Stance == Stance.Standing;
		ReadStance();
		// Only from standing: otherwise the same key just gets the player up
		Controller.JumpSpeed = canJump && Stance == Stance.Standing ? _before?.JumpSpeed ?? 0 : 0;
		if ( Match.IsFrozen ) return Vector3.Zero;
		// The arms are for either crawling or shooting
		if ( Stance == Stance.Prone && held is not null && (Input.Down( "attack1" ) || held.IsAimed) ) return Vector3.Zero;

		// Nobody walks while they shoot with one of these
		if ( held is Gun { IsAiming: true, Kind.Weapon.IsHeavy: true } && OnGround ) return Vector3.Zero;

		var weapon = held?.Kind?.Weapon;
		TendSprint( input, held );
		float speed = Speed * (weapon?.MoveScale ?? 1);
		speed *= Stance switch { Stance.Crouched => CrouchScale, Stance.Prone => ProneScale, _ => 1 };
		if ( held is { IsAimed: true } ) speed *= AimScale;
		if ( IsSprinting ) speed *= SprintScale;
		// Slow walkers still speed up at least this well, or friction would hold them back
		GroundAcceleration = (Stance switch { Stance.Standing => 9, Stance.Crouched => 12, _ => 19 }) * MathF.Max( 1, StopSpeed / MathF.Max( speed * input.Length, 1 ) );
		return Rotation.FromYaw( eyes.Yaw() ) * new Vector3( input.x < 0 ? input.x * BackScale : input.x, input.y * StrafeScale, 0 ) * speed;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateEyes();
		if ( !Controller.IsValid() ) return;
		float speed = Controller.IsOnGround ? Controller.Velocity.WithZ( 0 ).Length : 0;
		Stride = (Stride + speed * Time.Delta / StrideLength) % 1;
		// Only their own computer knows for sure
		if ( IsProxy ) IsSprinting = Expansion.IsOn && Stance == Stance.Standing && speed > Speed * (Held?.Kind?.Weapon.MoveScale ?? 1) * 1.2f;
		HearSteps( speed );
	}

	public override Transform CalculateEyeTransform() =>
		new( Controller.WorldPosition + Vector3.Up * _eyes * MathF.Abs( Controller.WorldTransform.UniformScale ), Controller.EyeAngles.ToRotation() );
}

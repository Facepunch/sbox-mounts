using Sandbox.Movement;

namespace IWEngine;

/// <summary>Moves a player as fast as a game does. Swimming, climbing, sitting and flying go before it.</summary>
[Hide]
public abstract partial class PlayerMove : MoveModeWalk
{
	// Speeds are in inches per second, like in the game
	internal const float Speed = 190, BackScale = 0.7f, StrafeScale = 0.8f, CrouchScale = 0.65f, ProneScale = 0.15f, AimScale = 0.4f;
	const float GroundFriction = 5.5f;
	/// <summary>How far one goes with both feet.</summary>
	internal const float StrideLength = 150;
	/// <summary>Running over bumps lifts the feet for a moment, which shouldn't get in the way.</summary>
	const float BumpTime = 0.15f;

	/// <summary>Whether it's what moves the player right now.</summary>
	internal bool IsUsed => Controller.IsValid() && Controller.Mode == this;
	/// <summary>How far along the player is with a pair of steps, from 0 to 1.</summary>
	internal float Stride { get; private set; }

	internal abstract IWMount Game { get; }
	/// <summary>Whether players should move like this now.</summary>
	private protected abstract bool IsWanted { get; }
	private protected abstract bool IsFrozen { get; }
	/// <summary>Whether the key to jump does that now. This is asked before anything else is done with the keys.</summary>
	private protected virtual bool CanJump( Vector3 input ) => true;
	/// <summary>Look at the keys, after it's known how the player stands.</summary>
	private protected virtual void ReadKeys( Vector3 input ) { }
	/// <summary>How fast the player really is, by what they'd be from how they stand and what they hold.</summary>
	private protected virtual float Adjust( float speed ) => speed;
	private protected BaseCombatWeapon Weapon => PlayerBody.WeaponOf( Controller );

	private protected bool OnGround => Controller.IsOnGround || Controller.TimeSinceGrounded < BumpTime;
	protected override void OnAwake()
	{
		base.OnAwake();
		Friction = GroundFriction;
		AirAcceleration = 1;
		AirSpeedCap = Speed;
		EnableBunnyHopping = false;
	}

	public override int Score( PlayerController controller ) => IsWanted ? 2 : -1000;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		input = input.ClampLength( 1 );
		var held = Weapon as IHeldGun;
		bool canJump = CanJump( input ) && Stance == Stance.Standing;
		ReadStance();
		// Only from standing: otherwise the same key just gets the player up
		Controller.JumpSpeed = canJump && Stance == Stance.Standing ? _before?.JumpSpeed ?? 0 : 0;
		ReadKeys( input );
		if ( IsFrozen ) return Vector3.Zero;
		// The arms are for either crawling or shooting
		if ( Stance == Stance.Prone && held is not null && (Input.Down( "attack1" ) || held.IsAimed) ) return Vector3.Zero;

		float speed = Speed * (held?.Info?.MoveScale ?? 1);
		speed *= Stance switch { Stance.Crouched => CrouchScale, Stance.Prone => ProneScale, _ => 1 };
		if ( held is { IsAimed: true } ) speed *= AimScale;
		speed = Adjust( speed );
		// Slow walkers still speed up at least this well, or friction would hold them back
		GroundAcceleration = (Stance switch { Stance.Standing => 9, Stance.Crouched => 12, _ => 19 }) * MathF.Max( 1, StopSpeed / MathF.Max( speed * input.Length, 1 ) );
		return Rotation.FromYaw( eyes.Yaw() ) * new Vector3( input.x < 0 ? input.x * BackScale : input.x, input.y * StrafeScale, 0 ) * speed;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateEyes();
		TendLean();
		if ( !Controller.IsValid() ) return;
		float speed = Controller.IsOnGround ? Controller.Velocity.WithZ( 0 ).Length : 0;
		Stride = (Stride + speed * Time.Delta / StrideLength) % 1;
		HearSteps( speed );
	}

	public override Transform CalculateEyeTransform() =>
		new( Controller.WorldPosition + (Vector3.Up * _eyes + LeanShift( Controller.EyeAngles.yaw, _leaned )) * MathF.Abs( Controller.WorldTransform.UniformScale ), Controller.EyeAngles.ToRotation() * LeanTurn( Lean ) );
}

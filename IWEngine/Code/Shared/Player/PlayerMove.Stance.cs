using Sandbox.Movement;

namespace IWEngine;

// Crouching, lying down and getting up again
public abstract partial class PlayerMove
{
	private protected const float CrouchHeight = 50, ProneHeight = 30;
	const float StandingEyes = 60, CrouchedEyes = 40, ProneEyes = 11;
	/// <summary>How fast the eyes go up and down between stances.</summary>
	const float EyeSpeed = 125;
	/// <summary>How long to hold the crouch key to lie down.</summary>
	const float ProneHold = 0.25f;
	/// <summary>How far one crawls between two sounds.</summary>
	const float CrawlStep = 22;

	internal Stance Stance { get; private set; }

	(float JumpSpeed, float DuckedHeight, string DuckButton)? _before;
	float _eyes = StandingEyes, _crawled;
	bool _crouchHeld, _standNext, _flat;
	TimeSince _sinceCrouch;

	string CrouchButton => _before?.DuckButton is { Length: > 0 } button ? button : "duck";
	/// <summary>The player is hurt too badly to get up.</summary>
	private protected virtual bool IsDown => false;
	/// <summary>Whether there is a key to crouch and another one to lie down.</summary>
	private protected abstract bool HasBothKeys { get; }
	/// <summary>Whether the key to crouch was pressed since the last time.</summary>
	private protected abstract bool TakeCrouch();
	/// <summary>Tell everyone else how the player stands.</summary>
	private protected abstract void Share( int stance );

	public override void OnModeBegin()
	{
		base.OnModeBegin();
		_before = (Controller.JumpSpeed, Controller.DuckedHeight, Controller.DuckButton);
		// The controller crouches for as long as its key is held, but here a tap is enough
		if ( !IsProxy ) Controller.DuckButton = "";
		_crouchHeld = false;
		_eyes = Controller.EyeTransform.Position.z - Controller.WorldPosition.z;
		Show( Controller.IsDucking ? Stance.Crouched : Stance.Standing );
	}

	public override void OnModeEnd( MoveMode next )
	{
		base.OnModeEnd( next );
		Stance = Stance.Standing;
		(_leans, _leaned) = (0, 0);
		EndClimb();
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
		Share( (int)stance );
		return true;
	}

	// From where the head is now, as the feet may be touching a slope
	bool Fits( float height ) => Fits( Controller.CurrentHeight - 1, height, Controller.WorldPosition );

	/// <summary>Is there nothing between two heights above a place?</summary>
	bool Fits( float from, float to, Vector3 feet )
	{
		float scale = MathF.Abs( Controller.WorldTransform.UniformScale ), side = Controller.BodyRadius * 0.45f;
		var box = new BBox( new Vector3( -side, -side, from ) * scale, new Vector3( side, side, to ) * scale );
		var hit = Scene.Trace.Box( box, feet, feet ).IgnoreGameObjectHierarchy( Controller.GameObject ).WithCollisionRules( Controller.Tags ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	void ReadStance()
	{
		if ( IsDown )
		{
			_crouchHeld = false;
			Change( Stance.Prone );
			return;
		}
		if ( Input.Pressed( "jump" ) && Stance != Stance.Standing )
		{
			_crouchHeld = false;
			Change( Stance.Standing );
			return;
		}
		if ( HasBothKeys )
		{
			// The game has a key to crouch and another one to lie down
			bool crouches = TakeCrouch(), lies = Input.Pressed( CrouchButton );
			_crouchHeld = false;
			if ( !crouches && !lies ) return;
			var wanted = crouches ? Stance.Crouched : Stance.Prone;
			if ( wanted == Stance.Crouched || OnGround ) Change( Stance == wanted ? Stance.Standing : wanted );
			return;
		}
		if ( Input.Pressed( CrouchButton ) )
		{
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

	void UpdateEyes() =>
		_eyes = _eyes.Approach( Stance switch { Stance.Standing => StandingEyes, Stance.Crouched => CrouchedEyes, _ => ProneEyes }, EyeSpeed * Time.Delta );

	/// <summary>How far one goes between two steps.</summary>
	private protected const float RunStep = 62;
	const float WalkStep = 44, WalkSpeed = 110, LoudFall = 160, HardFall = 520;
	private protected virtual float StepLength => RunStep;
	float _fall;
	bool _wasInAir;

	/// <summary>What the player stands on, by the game's name for that.</summary>
	private protected string Ground
	{
		get
		{
			var hit = Scene.Trace.Ray( Controller.WorldPosition + Vector3.Up * 8, Controller.WorldPosition + Vector3.Down * 24 ).IgnoreGameObjectHierarchy( Controller.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
			return Game?.GroundOf( hit.GameObject, hit.Surface ) ?? "default";
		}
	}

	/// <summary>Everyone hears everyone's feet, or their belly.</summary>
	void HearSteps( float speed )
	{
		if ( !Controller.IsOnGround )
		{
			_wasInAir |= Controller.TimeSinceGrounded > 0.15f;
			_fall = MathF.Max( _wasInAir ? _fall : 0, -Controller.Velocity.z );
			return;
		}
		if ( _wasInAir )
		{
			_wasInAir = false;
			if ( _fall > LoudFall ) HearLanding( _fall > HardFall );
			_crawled = 0;
			return;
		}
		if ( speed < 10 ) return;
		_crawled += speed * Time.Delta;
		bool lies = Stance == Stance.Prone, walks = speed < WalkSpeed;
		if ( _crawled < (lies ? CrawlStep : walks ? WalkStep : StepLength) ) return;
		_crawled = 0;
		HearStep( lies ? Pose.Crawl : walks ? Pose.Walk : Pose.Run, speed );
	}

	private protected abstract void HearLanding( bool hard );
	/// <param name="how">Crawling, walking or running.</param>
	private protected abstract void HearStep( Pose how, float speed );

	/// <summary>s&box people can't lie down, but they are flat when they swim fast. This is how far that is above the ground.</summary>
	const float SwimHeight = 26, SwimSpeed = 300, CrawlPace = 0.6f;

	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorState( renderer );
		if ( Stance != Stance.Prone )
		{
			if ( _flat ) ResetBody();
			return;
		}
		_flat = true;
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "b_swim", true );
		parameters.TrySet( "duck", 0f );
		foreach ( var name in new[] { "move_x", "wish_x" } ) parameters.TrySet( name, SwimSpeed );
		foreach ( var name in new[] { "move_y", "move_z", "wish_y", "wish_z" } ) parameters.TrySet( name, 0f );
		// Lie still when not going anywhere
		parameters.TrySet( "speed_scale", Controller.WishVelocity.Length > 1 ? CrawlPace : 0 );
		// The controller puts this back before every update
		renderer.LocalPosition += Vector3.Down * SwimHeight * MathX.Remap( _eyes, StandingEyes, ProneEyes, 0, 1 ).Clamp( 0, 1 );
	}

	void ResetBody()
	{
		_flat = false;
		if ( Controller.IsValid() && Controller.Renderer is { IsValid: true, Animation: { IsValid: true } animation } ) animation.Parameters.TrySet( "speed_scale", 1f );
	}
}

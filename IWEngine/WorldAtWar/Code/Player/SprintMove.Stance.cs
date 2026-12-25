using Sandbox.Movement;

namespace WorldAtWar;

enum Stance { Standing, Crouched, Prone, Down }

// Crouching, lying down and getting up again
public sealed partial class SprintMove
{
	const float CrouchHeight = 50, ProneHeight = 30;
	const float StandingEyes = 60, CrouchedEyes = 40, ProneEyes = 11, DownEyes = 22;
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
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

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
		if ( stance == Stance.Prone ) Sounds?.PlayFlat( "gear_player_prone" );
		Show( stance );
		SprintSystem.Share( Controller, (int)stance );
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

	/// <summary>Someone who is down can only crawl, until they get help.</summary>
	void StayDown()
	{
		IsSprinting = _wantsSprint = _crouchHeld = false;
		Change( Stance.Down );
	}

	void StandUp()
	{
		// Where there's no room for it
		if ( !Change( Stance.Standing ) && !Change( Stance.Crouched ) ) Change( Stance.Prone );
	}

	void ReadStance()
	{
		if ( Input.Pressed( "jump" ) && Stance != Stance.Standing )
		{
			_crouchHeld = false;
			Change( Stance.Standing );
			return;
		}
		if ( ZombiesMode.Restricts )
		{
			// The game has a key to crouch and another one to lie down
			bool crouches = ZombiesMode.Current.TakeCrouch(), lies = Input.Pressed( CrouchButton );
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
		_eyes = _eyes.Approach( Stance switch { Stance.Standing => StandingEyes, Stance.Crouched => CrouchedEyes, Stance.Prone => ProneEyes, _ => DownEyes }, EyeSpeed * Time.Delta );

	/// <summary>Scrape over the ground.</summary>
	void HearCrawl( float distance )
	{
		if ( Stance != Stance.Prone ) return;
		_crawled += distance;
		if ( _crawled < CrawlStep ) return;
		_crawled = 0;
		var ground = Controller.GroundSurface?.ResourceName ?? "";
		var kind = new[] { "concrete", "metal", "wood", "grass", "gravel", "dirt", "mud", "sand", "water" }.FirstOrDefault( x => ground.Contains( x, StringComparison.OrdinalIgnoreCase ) );
		if ( Sounds is { } sounds && sounds.FirstOf( $"step_prone_plr_{kind}", "step_prone_plr_default", "step_prone_plr_concrete" ) is { } name ) sounds.PlayFlat( name );
	}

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

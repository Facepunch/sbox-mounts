namespace BlackOps2;

partial class SoldierMove
{
	const float StandingEyes = 60, CrouchedEyes = 40, ProneEyes = 11, DownEyes = 22;
	/// <summary>How fast the eyes go up and down between stances.</summary>
	const float EyeSpeed = 125;

	float _eyes = StandingEyes;
	SoundHandle _slide;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		float goal = Stance switch { Stance.Standing => StandingEyes, Stance.Crouched => CrouchedEyes, Stance.Down => DownEyes, _ => ProneEyes };
		_eyes = _eyes.Approach( goal, EyeSpeed * Time.Delta );
	}

	public override Transform CalculateEyeTransform() =>
		new( Controller.WorldPosition + Vector3.Up * _eyes * MathF.Abs( Controller.WorldTransform.UniformScale ), Controller.EyeAngles.ToRotation() );

	/// <summary>s&box people can't lie down, but they are flat when they swim fast. This is how far that is above the ground.</summary>
	const float SwimHeight = 26, SwimSpeed = 300, CrawlPace = 0.6f;
	bool _flat;

	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorState( renderer );
		var parameters = renderer.Animation.Parameters;
		// The game's own people know how to lie down
		if ( Stance is not (Stance.Prone or Stance.Diving) || GetComponent<SoldierBody>() is { IsShown: true } )
		{
			if ( _flat ) ResetBody();
			return;
		}
		_flat = true;
		parameters.TrySet( "b_swim", true );
		parameters.TrySet( "duck", 0f );
		foreach ( var name in new[] { "move_x", "wish_x" } ) parameters.TrySet( name, SwimSpeed );
		foreach ( var name in new[] { "move_y", "move_z", "wish_y", "wish_z" } ) parameters.TrySet( name, 0f );
		// Lie still when not going anywhere
		parameters.TrySet( "speed_scale", IsDiving || Controller.WishVelocity.Length > 1 ? CrawlPace : 0 );
		// The controller puts this back before every update
		renderer.LocalPosition += Vector3.Down * SwimHeight * MathX.Remap( _eyes, StandingEyes, ProneEyes, 0, 1 ).Clamp( 0, 1 );
	}

	void ResetBody()
	{
		_flat = false;
		if ( Controller.IsValid() && Controller.Renderer is { IsValid: true, Animation: { IsValid: true } animation } ) animation.Parameters.TrySet( "speed_scale", 1f );
	}

	/// <summary>Play one of the game's movement sounds, which has one version for the player and one for the others.</summary>
	void Hear( string start, string end = "" )
	{
		Sounds?.PlayFlat( $"{start}plr{end}" );
		MovementSystem.ShareSound( Controller, $"{start}npc{end}" );
	}

	void StartSlide()
	{
		var ground = "_" + Ground( Controller.GroundSurface );
		Hear( "fly_dtp_land_", ground );
		Sounds?.PlayFlat( "fly_dtp_land_exert_plr" );
		_slide = Sounds?.Play( $"fly_dtp_slide_loop_plr{ground}", Controller.GameObject, Vector3.Zero );
		if ( !Controller.ThirdPerson ) Scene.Camera?.AddPunch( new Angles( 5, 0, 1.5f ), 1, 0.35f );
	}

	void StopSlide()
	{
		if ( _slide is not { } slide ) return;
		_slide = null;
		slide.Stop( 0.1f );
		Hear( "fly_dtp_slide_stop_", "_" + Ground( Controller.GroundSurface ) );
	}

	/// <summary>The game's name for what the ground is made of.</summary>
	static string Ground( Surface surface )
	{
		var name = surface?.ResourceName ?? "";
		return new[] { "concrete", "metal", "wood", "grass", "gravel", "dirt", "mud", "snow" }.FirstOrDefault( x => name.Contains( x, StringComparison.OrdinalIgnoreCase ) ) ?? "default";
	}
}

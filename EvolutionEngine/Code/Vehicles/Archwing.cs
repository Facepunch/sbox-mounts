using System;

namespace EvolutionEngine;

/// <summary>Wings that a player wears to fly in every direction. Their own weapons work while they fly.</summary>
[Title( "Archwing" ), Category( "Warframe" )]
public sealed class Archwing : WarframeVehicle
{
	/// <summary>Seconds to reach most of a new speed.</summary>
	const float Response = 0.35f;
	/// <summary>How far the pilot leans into full speed, in degrees.</summary>
	const float Lean = 55;

	[Property] public GameObject Wings { get; set; }
	/// <summary>Where the wings go relative to the pilot's upper back.</summary>
	[Property] public Vector3 BackOffset { get; set; }
	[Property] public float CruiseSpeed { get; set; } = 550;
	[Property] public float BoostSpeed { get; set; } = 1300;

	/// <summary>A number, because the engine can't send the enums of a mount.</summary>
	[Sync] int EngineState { get; set; }
	JetState Engine
	{
		get => (JetState)EngineState;
		set => EngineState = (int)value;
	}

	Vector3 _parkedPosition;
	Rotation _parkedRotation;

	protected override (float, Vector3) CameraPlace => (55, new Vector3( -190, -35, 25 ));
	protected override float TurnSharpness => 7;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Wings.IsValid() ) (_parkedPosition, _parkedRotation) = (Wings.LocalPosition, Wings.LocalRotation);
	}

	protected override Vector3 Drive( PlayerController driver, Vector3 velocity )
	{
		var look = driver.EyeAngles;
		var wish = WorldRotation * look.ToRotation() * Input.AnalogMove.ClampLength( 1 );
		if ( Input.Down( "jump" ) ) wish += Vector3.Up;
		if ( Input.Down( "duck" ) ) wish += Vector3.Down;
		Engine = wish.Length <= 0.1f ? JetState.Idle : Input.Down( "run" ) ? JetState.Thrust : Input.AnalogMove.x < -0.1f ? JetState.Reverse : JetState.Move;
		wish = wish.ClampLength( 1 ) * (Input.Down( "run" ) ? BoostSpeed : CruiseSpeed);

		velocity = Vector3.Lerp( velocity, wish, 1 - MathF.Exp( -Time.Delta / Response ) );
		// The feet stay off the ground.
		if ( FindGround( 6, out _ ) is { } height && height < 6 ) velocity.z = Math.Max( velocity.z, (6 - height) * 8 );

		// Leans like a skydiver: towards the ground going forward, and into the turns.
		var heading = Rotation.FromYaw( look.yaw );
		var local = heading.Inverse * (WorldRotation.Inverse * velocity) / CruiseSpeed;
		float pitch = (local.x.Clamp( -0.4f, 1.3f ) * Lean) - local.z.Clamp( -1, 1 ) * 25;
		Facing = heading * Rotation.From( pitch, 0, -local.y.Clamp( -1, 1 ) * 30 );
		return velocity;
	}

	protected override void OnParked() => Engine = JetState.Off;

	JetSounds _sounds;
	WingEffects _effects;
	SkinnedModelRenderer _model;

	/// <summary>What the engine does on every computer. The host's news of who drives can come first.</summary>
	JetState ShownEngine( bool hasDriver ) => !hasDriver ? JetState.Off : Engine == JetState.Off ? JetState.Idle : Engine;

	protected override void PlayEnter() => Play( "/Lotus/Sounds/Vehicles/Archwing/Generic/ArchwingSpaceAttach" );
	protected override void PlayLeave()
	{
		Play( "/Lotus/Sounds/Vehicles/Archwing/Generic/ArchwingSpaceDetach" );
		_effects?.Remove();
	}

	protected override void UpdateSounds( bool hasDriver )
	{
		_sounds ??= new( Library, Source, SoundsPath );
		Play( _sounds.Update( ShownEngine( hasDriver ), IsOwn, ShownSpeed, IsTurning ) );
	}

	protected override void StopSounds()
	{
		_sounds?.Stop();
		_sounds = null;
	}

	protected override void UpdateEffects( bool hasDriver )
	{
		if ( !Wings.IsValid() ) return;
		_effects ??= new( Mount.Effects, new FxAnchor( Wings, PlaceOf ), GameObject, EffectsPath, SoundsPath );
		_effects.Update( ShownEngine( hasDriver ), IsOwn, ShownSpeed, BoostSpeed / ModelLoader.InchesPerMeter, Scene.Camera );
	}

	protected override void StopEffects()
	{
		_effects?.Stop();
		_effects = null;
	}

	protected override void PlayDestroyed() => _effects?.Remove();

	/// <summary>Effects for bones that only the body of a Warframe has go to the upper back.</summary>
	Transform? PlaceOf( string bone )
	{
		if ( !_model.IsValid() ) _model = Wings.GetComponent<SkinnedModelRenderer>();
		if ( _model.IsValid() && _model.TryGetBoneTransform( bone, out var place ) ) return place;
		return new Transform( Wings.WorldPosition - Wings.WorldRotation * BackOffset, Wings.WorldRotation );
	}

	public override void UpdatePlayerAnimator( PlayerController controller, SkinnedModelRenderer renderer )
	{
		base.UpdatePlayerAnimator( controller, renderer );
		// The pose for hanging in the air.
		renderer.Animation.Parameters.TrySet( "b_noclip", true );
		renderer.Animation.Parameters.TrySet( "b_grounded", false );
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !Wings.IsValid() ) return;
		// The pilot's back moves with their pose.
		var body = GetOccupant() is { } pilot ? pilot.Renderer : null;
		if ( body.IsValid() && body.TryGetBoneTransform( "spine_2", out var back ) )
		{
			Wings.WorldRotation = Visuals.WorldRotation;
			Wings.WorldPosition = back.Position + Visuals.WorldRotation * BackOffset;
		}
		else (Wings.LocalPosition, Wings.LocalRotation) = (_parkedPosition, _parkedRotation);
	}
}

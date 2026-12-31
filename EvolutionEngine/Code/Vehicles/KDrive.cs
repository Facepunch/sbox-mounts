using System;

namespace EvolutionEngine;

/// <summary>A hoverboard. It speeds towards where the rider steers, and keeps its speed in the air.</summary>
[Title( "K-Drive" ), Category( "Warframe" )]
public sealed class KDrive : WarframeVehicle
{
	const float HoverHeight = 14;
	const float Acceleration = 900;
	const float Braking = 500;
	/// <summary>Degrees per second.</summary>
	const float TurnSpeed = 170;
	/// <summary>How quickly the board stops drifting sideways.</summary>
	const float Grip = 3.5f;

	/// <summary>The rider stands sideways on it.</summary>
	const float StanceYaw = 65;

	const string SoundFolder = "/Lotus/Sounds/Vehicles/Venus/VenusHoverboard/";
	/// <summary>Slower landings are neither heard nor seen, in metres per second.</summary>
	const float ShownLandSpeed = 6;
	/// <summary>The least speed for the sounds of a landing, a harder one and the hardest, in metres per second.</summary>
	const float LandSpeed = 9, MediumLandSpeed = 20, HardLandSpeed = 30;

	[Property] public GameObject Board { get; set; }
	[Property] public GameObject Seat { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float SprintSpeed { get; set; }
	[Property] public float JumpSpeed { get; set; }

	/// <summary>A number, because the engine can't send the enums of a mount.</summary>
	[Sync] int EngineState { get; set; }
	JetState Engine
	{
		get => (JetState)EngineState;
		set => EngineState = (int)value;
	}

	float _heading;
	bool _flying;
	bool _started;
	TimeSince _jumped = 100;
	Vector3 _normal = Vector3.Up;

	protected override (float, Vector3) CameraPlace => (70, new Vector3( -190, 0, 30 ));

	protected override Vector3 Drive( PlayerController driver, Vector3 velocity )
	{
		if ( !_started )
		{
			_started = true;
			_heading = 0;
		}
		var input = Input.AnalogMove.ClampLength( 1 );
		var flat = velocity.WithZ( 0 );
		float turned = 0;
		if ( input.Length > 0.1f )
		{
			float wanted = driver.EyeAngles.yaw + MathF.Atan2( input.y, input.x ).RadianToDegree();
			turned = Angles.NormalizeAngle( wanted - _heading );
			float step = TurnSpeed * Time.Delta;
			_heading += turned.Clamp( -step, step );
		}
		var forward = WorldRotation * Rotation.FromYaw( _heading ).Forward;

		var height = _jumped < 0.2f ? null : FindGround( HoverHeight + StepHeight, out _normal );
		if ( height is null ) _normal = Vector3.Up;
		float along = flat.Dot( forward );
		if ( height is not null )
		{
			float target = input.Length > 0.1f ? Input.Down( "run" ) ? SprintSpeed : Speed : 0;
			// Turning around first slows it down.
			if ( MathF.Abs( turned ) > 100 ) target *= 0.3f;
			along = along.Approach( target, (target > along ? Acceleration : Braking) * Time.Delta );
			flat = forward * along + (flat - forward * flat.Dot( forward )) * MathF.Exp( -Time.Delta * Grip );
		}

		float rise = velocity.z;
		if ( height is { } above )
		{
			rise = ((HoverHeight - above) * 9).Clamp( -500, 500 );
			if ( _flying && velocity.z < -ShownLandSpeed * ModelLoader.InchesPerMeter ) ShowLanding( -velocity.z / ModelLoader.InchesPerMeter );
			if ( Input.Pressed( "jump" ) )
			{
				(rise, _jumped) = (JumpSpeed, 0);
				ShowJump();
			}
		}
		else rise += Gravity * Time.Delta;

		_flying = height is null;
		Engine = input.Length <= 0.1f ? JetState.Idle : Input.Down( "run" ) ? JetState.Thrust : JetState.Move;

		// Follows the slope, leans into turns and lifts its nose in a jump.
		var heading = Rotation.FromYaw( _heading );
		var up = heading.Inverse * (WorldRotation.Inverse * _normal);
		float pitch = MathF.Atan2( up.x, up.z ).RadianToDegree() - (height is null ? (rise * 0.04f).Clamp( -20, 20 ) : 0);
		float roll = -MathF.Atan2( up.y, up.z ).RadianToDegree() - (turned * 0.35f).Clamp( -25, 25 ) * (along / Speed).Clamp( 0, 1 );
		Facing = heading * Rotation.From( pitch, 0, roll );
		return flat.WithZ( rise );
	}

	protected override void OnParked() => (_started, _flying, Engine) = (false, false, JetState.Off);

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowJump() => Play( SoundFolder + "AnimSounds/VenusHoverboardJumpSmall3D" );

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowLanding( float speed )
	{
		if ( speed > LandSpeed ) Play( SoundFolder + "AnimSounds/VenusHoverboardLand" + (speed > HardLandSpeed ? "Large3D" : speed > MediumLandSpeed ? "Medium3D" : "3D") );
		_effects?.Land( speed );
	}

	JetSounds _sounds;
	BoardEffects _effects;
	SkinnedModelRenderer[] _parts;

	/// <summary>What the engine does on every computer. The host's news of who drives can come first.</summary>
	JetState ShownEngine( bool hasDriver ) => !hasDriver ? JetState.Off : Engine == JetState.Off ? JetState.Idle : Engine;

	protected override void PlayEnter() => Play( SoundFolder + "VenusHoverboardMount" );
	protected override void PlayLeave() => Play( SoundFolder + "VenusHoverboardMountDismount" );

	protected override void UpdateSounds( bool hasDriver )
	{
		_sounds ??= new( Library, Source, SoundsPath, SoundFolder + "VenusHoverboardSeq" );
		Play( _sounds.Update( ShownEngine( hasDriver ), IsOwn, ShownSpeed, IsTurning ) );
	}

	protected override void StopSounds()
	{
		_sounds?.Stop();
		_sounds = null;
	}

	protected override void UpdateEffects( bool hasDriver )
	{
		if ( !Board.IsValid() ) return;
		_effects ??= new( Mount.Effects, new FxAnchor( Board, PlaceOf ), EffectsPath, SoundsPath );
		_effects.Update( ShownEngine( hasDriver ), IsOwn, ShownSpeed, SprintSpeed / ModelLoader.InchesPerMeter, Scene.Camera );
	}

	protected override void StopEffects()
	{
		_effects?.Stop();
		_effects = null;
	}

	protected override bool HasExplosion => true;

	protected override void PlayDestroyed()
	{
		_effects?.Explode();
		PlayBehind( "/Lotus/Sounds/Enemies/Eidolon/EidolonSkiff/EidolonSkiffExplosion" );
	}

	/// <summary>The board is made of several models, and the first is the deck. Effects for bones that no model has go there.</summary>
	Transform? PlaceOf( string bone )
	{
		_parts ??= Board.GetComponentsInChildren<SkinnedModelRenderer>().ToArray();
		foreach ( var part in _parts )
			if ( part.IsValid() && part.TryGetBoneTransform( bone, out var place ) ) return place;
		return _parts.Length > 0 && _parts[0].IsValid() ? _parts[0].WorldTransform : Board.WorldTransform;
	}

	public override void UpdatePlayerAnimator( PlayerController controller, SkinnedModelRenderer renderer )
	{
		base.UpdatePlayerAnimator( controller, renderer );
		renderer.Animation.Parameters.TrySet( "duck", 0.45f );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Seat.IsValid() ) Seat.LocalRotation = Rotation.FromYaw( StanceYaw );
		// Floats a little.
		if ( Board.IsValid() ) Board.LocalPosition = Vector3.Up * MathF.Sin( Time.Now * 2.2f ) * 0.8f;
	}
}

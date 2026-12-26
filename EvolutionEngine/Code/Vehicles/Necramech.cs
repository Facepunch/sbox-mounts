using System;

namespace EvolutionEngine;

/// <summary>Walks, jumps with rockets, slides, shoots the gun on its arm and punches. The driver is inside and can't be seen.</summary>
[Title( "Necramech" ), Category( "Warframe" )]
public sealed class Necramech : WarframeVehicle
{
	/// <summary>How much faster than their animations they walk, to keep up with a player on foot.</summary>
	const float Hurry = 1.4f;
	const float Acceleration = 1400;
	const float AirAcceleration = 500;
	const float JumpSpeed = 340;
	const float BoostSpeed = 280;
	const float BoostTime = 1.5f;
	const float SlideSpeed = 700;
	const float SlideTime = 1.1f;
	const float LandTime = 0.3f;
	const float PunchRadius = 60;
	/// <summary>The gun can't point much further than this without going through the body.</summary>
	const float MaxArmPitch = 50;

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	/// <summary>The speeds of the animations.</summary>
	[Property] public float WalkSpeed { get; set; }
	[Property] public float RunSpeed { get; set; }
	[Property] public float SprintSpeed { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float FireDelay { get; set; }
	[Property] public float Range { get; set; }
	[Property] public float Spread { get; set; } = 0.012f;
	/// <summary>The game's sounds for when it moves.</summary>
	[Property] public string WalkSounds { get; set; }
	[Property] public float PunchDamage { get; set; } = 150;
	[Property] public List<float> PunchDurations { get; set; } = [];

	[Sync] string Motion { get; set; } = "idle";
	[Sync] float Pace { get; set; } = 1;
	[Sync] float ArmPitch { get; set; }

	TimeUntil _nextShot, _nextAllowedShot, _nextAllowedPunch, _punchEnds, _punchHits;
	TimeSince _landed, _slideStarted = 100, _jumped = 100;
	bool _grounded, _punching, _punchPending, _sliding;
	int _punch;
	float _boost = BoostTime;
	float _shownPitch;
	readonly List<ModelRenderer> _hidden = [];
	List<BoneCollection.Bone> _arm;

	protected override (float, Vector3) CameraPlace => (HullHeight * 0.95f, new Vector3( -170, -55, 15 ));

	protected override Vector3 Drive( PlayerController driver, Vector3 velocity )
	{
		var look = driver.EyeAngles;
		var heading = Rotation.FromYaw( look.yaw );
		Facing = heading;
		ArmPitch = look.pitch.Clamp( -MaxArmPitch, MaxArmPitch );

		bool shooting = Input.Down( "attack1" ) && !_punching;
		if ( shooting && _nextShot <= 0 )
		{
			_nextShot = FireDelay;
			Shoot( FindAim( driver ) );
		}
		if ( Input.Pressed( "attack2" ) && !_punching && PunchDurations.Count > 0 )
		{
			_punch = (_punch + 1) % PunchDurations.Count;
			(_punching, _punchPending) = (true, true);
			_punchEnds = PunchDurations[_punch];
			_punchHits = PunchDurations[_punch] * 0.35f;
		}
		if ( _punchPending && _punchHits <= 0 )
		{
			_punchPending = false;
			Punch( WorldRotation * heading.Forward );
		}
		if ( _punching && _punchEnds <= 0 ) _punching = false;

		var input = Input.AnalogMove.ClampLength( 1 );
		bool sprinting = Input.Down( "run" ) && input.x > 0.5f && !shooting;
		float speed = Hurry * (_punching ? WalkSpeed * 0.5f : sprinting ? SprintSpeed : shooting ? WalkSpeed * 1.5f : input.x > 0.5f ? RunSpeed : RunSpeed * 0.65f);
		var wish = WorldRotation * heading * input * speed;
		var flat = velocity.WithZ( 0 );

		var height = _jumped < 0.2f ? null : FindGround( _grounded ? StepHeight : 2, out _ );
		if ( height is not null && !_grounded ) _landed = 0;
		_grounded = height is not null;

		if ( Input.Pressed( "duck" ) && _grounded && input.Length > 0.1f && _slideStarted > SlideTime + 0.6f )
		{
			(_sliding, _slideStarted) = (true, 0);
			flat = wish.Normal * SlideSpeed;
		}
		if ( _sliding && (_slideStarted > SlideTime || !Input.Down( "duck" )) ) _sliding = false;
		if ( !_sliding ) flat = Approach( flat, wish, (_grounded ? Acceleration : AirAcceleration) * Time.Delta );

		float rise = velocity.z;
		bool boosting = false;
		if ( _grounded )
		{
			_boost = BoostTime;
			// Follows steps and slopes without a jolt.
			rise = (-height.Value / Time.Delta * 0.3f).Clamp( -450, 450 );
			if ( Input.Pressed( "jump" ) )
			{
				(_grounded, _jumped, _sliding) = (false, 0, false);
				rise = JumpSpeed;
			}
		}
		else
		{
			boosting = Input.Down( "jump" ) && _jumped > 0.35f && _boost > 0;
			if ( boosting )
			{
				_boost -= Time.Delta;
				rise = Math.Min( Math.Max( rise, -200 ) + 1500 * Time.Delta, Math.Max( BoostSpeed, rise ) );
			}
			else rise += Gravity * Time.Delta;
		}

		(Motion, Pace) = PickMotion( heading.Inverse * (WorldRotation.Inverse * flat), boosting, sprinting, shooting );
		return flat.WithZ( rise );
	}

	(string, float) PickMotion( Vector3 local, bool boosting, bool sprinting, bool shooting )
	{
		if ( _punching ) return ($"attack{_punch}", 1);
		if ( _sliding ) return ("slide", 1);
		if ( !_grounded ) return (boosting ? "boost" : _jumped < 0.4f ? "jump" : "fall", 1);
		float speed = local.Length;
		if ( speed < 15 ) return (_landed < LandTime ? "land" : "combat", 1);
		if ( MathF.Abs( local.y ) > MathF.Abs( local.x ) ) return (local.y > 0 ? "left" : "right", PaceOf( speed, WalkSpeed ));
		if ( local.x < 0 ) return ("back", PaceOf( speed, WalkSpeed ));
		return sprinting ? ("sprint", PaceOf( speed, SprintSpeed )) : shooting ? ("walk", PaceOf( speed, WalkSpeed )) : ("run", PaceOf( speed, RunSpeed ));

		// Feet match the ground.
		static float PaceOf( float speed, float clipSpeed ) => clipSpeed > 1 ? (speed / clipSpeed).Clamp( 0.5f, 2.2f ) : 1;
	}

	static Vector3 Approach( Vector3 from, Vector3 to, float step ) => from.Distance( to ) <= step ? to : from + (to - from).Normal * step;

	protected override void OnParked()
	{
		(Motion, Pace, ArmPitch) = ("idle", 1, 0);
		(_punching, _punchPending, _sliding) = (false, false, false);
	}

	[Rpc.Host]
	void Shoot( Vector3 target )
	{
		if ( !IsFromDriver( out var driver ) || _nextAllowedShot > 0 ) return;
		// Requests don't arrive evenly.
		_nextAllowedShot = FireDelay * 0.7f;
		// From the shoulder, or it would shoot past whatever stands closer than the muzzle.
		var shoulder = WorldPosition + Vector3.Up * HullHeight * 0.65f;
		var direction = ((target - shoulder).Normal + Vector3.Random * Spread).Normal;
		var trace = Scene.Trace.Ray( shoulder, shoulder + direction * Range ).IgnoreGameObjectHierarchy( GameObject )
			.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes( true ).Run();
		BaseCombatWeapon.ShootBullet( trace, Damage, 200, driver.GameObject, GameObject, new TagSet( ["bullet"] ) );
		ShowShot( trace.EndPosition, trace.Hit ? trace.Normal : default );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowShot( Vector3 to, Vector3 normal )
	{
		_effects?.Shoot( to, normal );
		_sounds?.OnShot();
		if ( Source is not null ) Library.Weapon( WarframeVehicles.MechGun ).PlayShot( Source, IsOwn );
	}

	[Rpc.Host]
	void Punch( Vector3 direction )
	{
		if ( !IsFromDriver( out var driver ) || _nextAllowedPunch > 0 || PunchDurations.Count == 0 ) return;
		_nextAllowedPunch = PunchDurations.Min() * 0.7f;
		var centre = WorldPosition + Vector3.Up * HullHeight * 0.4f + direction.WithZ( 0 ).Normal * (HullRadius + PunchRadius * 0.7f);
		Vector3? hit = null;
		foreach ( var target in Scene.FindInPhysics( new Sphere( centre, PunchRadius ) ).Select( x => x.Root ).Where( x => x != GameObject.Root ).Distinct().ToList() )
		{
			if ( !EntityEffects.CanSee( GameObject, WorldPosition + Vector3.Up * HullHeight * 0.5f, target, target.GetBounds().Center ) ) continue;
			hit ??= target.GetBounds().ClosestPoint( centre - direction * PunchRadius );
			if ( target.GetComponent<Rigidbody>() is { MotionEnabled: true } body ) body.Velocity += (direction + Vector3.Up * 0.4f) * 350;
			target.GetComponentInChildren<Component.IDamageable>()?.OnDamage( new DamageInfo( PunchDamage, driver.GameObject, GameObject ) { Position = centre, Tags = new TagSet( ["melee"] ) } );
		}
		if ( hit is { } at ) ShowPunch( at, -direction.WithZ( 0 ).Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowPunch( Vector3 at, Vector3 normal )
	{
		Play( "/Lotus/Sounds/Vehicles/NechroMech/NechroMechGrabImpact" );
		_effects?.Punch( at, normal );
	}

	MechSounds _sounds;
	MechEffects _effects;

	protected override void PlayEnter() => _sounds?.Play( "SFXNechroMechServoFast", IsOwn );
	protected override void PlayLeave() => _sounds?.Play( "SFXNechroMechServoSlow", IsOwn );

	protected override void UpdateSounds( bool hasDriver )
	{
		if ( !Renderer.IsValid() ) return;
		_sounds ??= new( Mount, Source, SoundsPath, WalkSounds );
		var sequence = Renderer.Sequence;
		// The animation follows in the same frame.
		_sounds.Update( Motion, sequence.Name == Motion ? sequence.TimeNormalized : 0, IsOwn, ShownSpeed, FindStep, ( effect, ground ) => _effects?.Step( effect, ground ) );
	}

	protected override void StopSounds()
	{
		_sounds?.Stop();
		_sounds = null;
	}

	/// <summary>What a foot steps on.</summary>
	/// <param name="bone">Above the place, or null for the middle of the mech.</param>
	SceneTraceResult FindStep( string bone )
	{
		var from = (bone is null ? null : PlaceOf( bone ))?.Position ?? WorldPosition;
		return Scene.Trace.Ray( from.WithZ( MathF.Max( from.z, WorldPosition.z + StepHeight ) ), from.WithZ( WorldPosition.z - StepHeight ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run();
	}

	protected override void UpdateEffects( bool hasDriver )
	{
		if ( !Renderer.IsValid() ) return;
		_effects ??= new( Mount, new FxAnchor( Renderer.GameObject, PlaceOf ), EffectsPath );
		_effects.Update( hasDriver, Motion );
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
		PlayBehind( "/Lotus/Sounds/Vehicles/NechroMech/NechroMechDeath" );
	}

	/// <summary>Where a bone is on the screen, with the arm that aims. The mech itself for one that it lacks.</summary>
	Transform? PlaceOf( string name )
	{
		if ( !Renderer.IsValid() ) return null;
		if ( name == MechEffects.MuzzleBone )
		{
			var muzzle = Renderer.GetAttachment( NpcModelLoader.MuzzleAttachment ) is { } end ? TurnWithArm( end.Position ) : WorldPosition + Vector3.Up * HullHeight * 0.65f;
			return new Transform( muzzle, ArmTurn * Renderer.WorldRotation );
		}
		if ( Renderer.Model.Bones.GetBone( name ) is not { } bone || !Renderer.TryGetBoneTransformAnimation( bone, out var place ) ) return Renderer.WorldTransform;
		return _arm?.Contains( bone ) == true ? new Transform( TurnWithArm( place.Position ), ArmTurn * place.Rotation ) : place;
	}

	protected override void DrawHud( Painter hud, Vector2 screen )
	{
		base.DrawHud( hud, screen );
		hud.Fill = Color.White;
		hud.Circle( screen / 2, 3 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() ) return;
		var sequence = Renderer.Sequence;
		sequence.PlaybackRate = Pace;
		if ( sequence.Name == Motion ) return;
		sequence.Blending = true;
		sequence.Looping = Motion is not ("jump" or "land") && !Motion.StartsWith( "attack", StringComparison.Ordinal );
		sequence.Name = Motion;
		sequence.Time = 0;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		HideDriver();
		AimArm();
	}

	/// <summary>Every frame, because the player's own code and new clothes can show them again.</summary>
	void HideDriver()
	{
		var driver = GetOccupant();
		if ( !driver.IsValid() )
		{
			ShowDriver();
			return;
		}
		foreach ( var renderer in driver.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( !renderer.SceneObject.IsValid() || !renderer.SceneObject.RenderingEnabled ) continue;
			renderer.SceneObject.RenderingEnabled = false;
			if ( !_hidden.Contains( renderer ) ) _hidden.Add( renderer );
		}
	}

	void ShowDriver()
	{
		foreach ( var renderer in _hidden.Where( x => x.IsValid() && x.SceneObject.IsValid() ) ) renderer.SceneObject.RenderingEnabled = true;
		_hidden.Clear();
	}

	/// <summary>Also when it is destroyed with the driver inside.</summary>
	protected override void OnDisabled()
	{
		ShowDriver();
		base.OnDisabled();
	}

	Vector3 TurnWithArm( Vector3 position )
		=> _arm is { Count: > 0 } && Renderer.TryGetBoneTransformAnimation( _arm[0], out var pivot ) ? pivot.Position + ArmTurn * (position - pivot.Position) : position;

	Rotation ArmTurn => Rotation.FromAxis( Renderer.WorldRotation.Left, _shownPitch );

	/// <summary>The game's animations aim straight ahead. This turns the arm with the gun up and down at the shoulder.</summary>
	void AimArm()
	{
		if ( !Renderer.IsValid() || !Renderer.SceneModel.IsValid() ) return;
		_shownPitch = _shownPitch.LerpTo( ArmPitch, 1 - MathF.Exp( -Time.Delta * 15 ) );
		if ( _arm is null )
		{
			_arm = [];
			if ( Renderer.Model.Bones.GetBone( "GAME_R1_ARM0" ) is { } shoulder ) AddBones( shoulder );
		}
		if ( _arm.Count == 0 || !Renderer.TryGetBoneTransformAnimation( _arm[0], out var pivot ) ) return;
		var turn = ArmTurn;
		foreach ( var bone in _arm )
			if ( Renderer.TryGetBoneTransformAnimation( bone, out var place ) )
				Renderer.SceneModel.SetBoneWorldTransform( bone.Index, new Transform( pivot.Position + turn * (place.Position - pivot.Position), turn * place.Rotation, place.Scale ) );

		void AddBones( BoneCollection.Bone bone )
		{
			_arm.Add( bone );
			foreach ( var child in bone.Children ) AddBones( child );
		}
	}
}

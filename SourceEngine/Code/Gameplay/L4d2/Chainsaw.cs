namespace Source1.L4d2;

public sealed class Chainsaw : MeleeWeapon
{
	[Sync( SyncFlags.FromHost )] public bool Revving { get; private set; }

	float _fuelTime;
	bool _throttleHeld;
	enum MotorState { Off, Starting, Idle, Revving }
	MotorState _motorState;
	SoundHandle _motor;
	SoundHandle _transition;
	SoundHandle _fleshSound;
	GameObject _lastCut;
	TimeUntil _nextFleshSound;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( Application.IsDedicatedServer ) return;
		_motorState = MotorState.Starting;
		PlayTransition( "Chainsaw.Start" );
	}

	void PlayTransition( string name )
	{
		_transition?.Stop();
		if ( Sounds.Sound( name, "l4d2" ) is { } sound )
			_transition = Sounds.PlayWeaponSound( this, sound );
	}

	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences =>
		[("idle2rev", false), ("rev", true), ("rev2idle", false)];

	internal override string SelectIdleClip( WeaponClips clips ) => Revving ? "rev" : null;
	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		body.Animation.Parameters.TrySet( "holdtype_pose", Revving ? 1f : 0f );
	}

	public override bool CanReload() => false;
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		if ( !_throttleHeld )
		{
			_throttleHeld = true;
			SetThrottle( true );
		}
		var aim = AimRay;
		// The retail blade wanders across a 30-degree cone with little vertical travel.
		aim.Forward = aim.Forward.WithAimCone( 30, 4 );
		var hit = Scene.Trace.Ray( aim, Range ).Size( Vector3.One * 4 ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).Run();
		SetNextPrimaryFire( SwingDelay );
		ResolveSwing( aim, hit );
	}

	protected override void SwingEffects( ShotEffect shot )
	{
		if ( !shot.Hit ) return;
		// Contact ticks continue while the authored attack gesture plays.
		if ( WeaponModel is SourceViewModel view && view.IsPlayingActivity( "ACT_VM_SWINGHIT" ) ) shot.NoEvents = true;
		base.SwingEffects( shot );
	}

	// Retail uses chainsaw_damage and chainsaw_attack_force for contact, overriding the script.
	protected override void ApplySwing( SceneTraceResult contact, float damage )
	{
		if ( contact.Hit ) ShootBullet( contact, 100, 400, hitboxTags: false );
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( Splash( shot ) ) return;
		ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ) );
		if ( !shot.HitObject.IsValid() ) return;
		var victim = shot.HitObject.GetComponentInParent<PlayerController>()?.GameObject
			?? shot.HitObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( victim is null || (victim == _lastCut && _nextFleshSound > 0) ) return;
		if ( Sounds.Sound( "Chainsaw.Gore", "l4d2" ) is not { } sound ) return;

		// Retail repeats the body-channel cue about once a second during sustained contact.
		if ( victim == _lastCut ) _fleshSound?.Stop();
		_lastCut = victim;
		_nextFleshSound = 1;
		_fleshSound = Sound.Play( sound, shot.HitPosition );
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( _throttleHeld && !Input.Down( "attack1" ) ) ReleaseThrottle();
	}

	void ReleaseThrottle()
	{
		_throttleHeld = false;
		SetThrottle( false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SetThrottle( bool throttle )
	{
		if ( throttle && (!IsActive || IsDeploying || Clip1 <= 0) ) return;
		Revving = throttle;
	}

	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack()
	{
		if ( _throttleHeld ) ReleaseThrottle();
		GetComponent<L4d.SurvivorShove>().Swing();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !Revving || !IsActive || !Inventory.IsValid() ) return;
		_fuelTime += Time.Delta;
		if ( _fuelTime < 1 ) return;
		_fuelTime -= 1;
		if ( --Clip1 <= 0 ) Inventory.Remove( this );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !IsActive || !HasOwner || IsDeploying ) return;
		var next = Revving ? MotorState.Revving : MotorState.Idle;
		if ( _motorState == next ) return;
		if ( _motorState is MotorState.Idle or MotorState.Revving && WeaponModel is SourceViewModel view ) view.OnThrow( Revving ? "idle2rev" : "rev2idle" );
		if ( Revving ) _transition?.Stop();
		else if ( _motorState == MotorState.Revving ) PlayTransition( "Chainsaw.Die" );
		_motorState = next;
		_motor?.Stop();
		if ( Sounds.Sound( Revving ? "Chainsaw.FullThrottle" : "Chainsaw.Idle", "l4d2" ) is { } sound )
			_motor = Sounds.PlayWeaponSound( this, sound );
	}

	protected override void OnHolstered()
	{
		Holder?.Renderer?.Animation.Parameters.TrySet( "holdtype_pose", 0f );
		if ( Networking.IsHost ) Revving = false;
		_throttleHeld = false;
		StopMotor();
		base.OnHolstered();
	}

	void StopMotor()
	{
		if ( _motorState == MotorState.Off ) return;
		_motorState = MotorState.Off;
		var position = _motor.IsValid() ? _motor.Position : WorldPosition;
		_motor?.Stop();
		_motor = null;
		_transition?.Stop();
		if ( Sounds.Sound( "Chainsaw.Stop", "l4d2" ) is { } sound )
			_transition = Sound.Play( sound, position );
	}

	protected override void OnDisabled()
	{
		StopMotor();
		base.OnDisabled();
	}
}

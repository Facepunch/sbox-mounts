namespace Source1.BlackMesa;

/// <summary>weapon_gluon: a continuous beam while attack1 is held, spending uranium as it burns whatever it touches.</summary>
public sealed class GluonGun : Weapon
{
	const float Range = 1536;
	const float TickInterval = 0.1f;
	const float DamagePerTick = 23;
	const int AmmoPerTick = 1;

	[Sync( SyncFlags.FromHost )] public bool Firing { get; private set; }
	[Sync( SyncFlags.FromHost )] Vector3 EndPoint { get; set; }
	TimeUntil _nextTick;
	SoundHandle _hum;
	bool _wasFiring;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanSecondaryAttack() => false;

	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => [("fire1", false), ("fire2", true), ("fire_end", false)];
	internal override string SelectIdleClip( WeaponClips clips ) => Firing ? "fire2" : null;

	public override void PrimaryAttack() => Start();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Start()
	{
		if ( Firing || !IsActive || !HasOwner || !HasPrimaryAmmo() ) return;
		Firing = true;
		_nextTick = 0;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !Firing ) return;
		if ( !IsActive || !HasOwner || !HasPrimaryAmmo() || !Owner.IsValid() || !HeldByOwner() )
		{
			Stop();
			return;
		}
		if ( _nextTick > 0 ) return;
		_nextTick = TickInterval;
		if ( !TakePrimaryAmmo( AmmoPerTick ) )
		{
			Stop();
			return;
		}
		var aim = AimRay;
		var hit = Scene.Trace.Ray( aim, Range ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile", "source1_sky" ).UseHitboxes().Run();
		EndPoint = hit.EndPosition;
		if ( hit.Hit ) BeamEffect.Hurt( hit, DamagePerTick, aim.Forward, Attacker, GameObject, DamagePerTick * 6 );
	}

	/// <summary>The owner's client reports the trigger; the host holds the beam on while it stays down.</summary>
	bool HeldByOwner() => _lastHeld < 0.35f;
	TimeSince _lastHeld;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( HasOwner && !IsProxy && IsActive && Input.Down( "attack1" ) ) Hold();
		UpdateEffects();
	}

	TimeUntil _nextHold;

	void Hold()
	{
		if ( _nextHold > 0 ) return;
		_nextHold = 0.1f;
		ReportHeld();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ReportHeld()
	{
		_lastHeld = 0;
		if ( !Firing ) Start();
	}

	void Stop()
	{
		Firing = false;
		SetNextFire( 0.3f );
	}

	const string ViewMuzzle = "Fire01";
	static readonly Color CoreColor = new( 0.5f, 0.8f, 1f );
	GameObject _anchor, _tip, _startFx, _beamFx, _endFx;
	LineRenderer _core;

	void UpdateEffects()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Firing )
		{
			if ( !_wasFiring )
			{
				_wasFiring = true;
				if ( WeaponModel is ViewModel view ) view.OnAttack();
				else (WeaponModel as WeaponWorldModel)?.OnAttack();
				if ( Sounds.WeaponSound( this, "special1" ) is { } start ) _hum = Sounds.PlayWeaponSound( this, start );
				PostWeaponEvent( WeaponEvents.Attack );
			}
			UpdateBeam();
			return;
		}
		if ( !_wasFiring ) return;
		_wasFiring = false;
		ClearBeam();
		_hum?.Stop( 0.1f );
		Sounds.PlayWeaponSound( this, "special3" );
		if ( WeaponModel is ViewModel ending ) ending.PlaySequence( "fire_end" );
	}

	/// <summary>The beam is the game's own particle systems, strung from the muzzle to the end of the trace.</summary>
	void UpdateBeam()
	{
		var muzzle = BeamEffect.Muzzle( WeaponModel, ViewMuzzle );
		if ( !muzzle.IsValid() ) return;
		if ( muzzle != _anchor )
		{
			ClearBeam();
			_anchor = muzzle;
			var mount = MountContent.OfWeapon( this );
			var suffix = WeaponModel is ViewModel && !IsProxy ? "" : "_thirdperson";
			_tip = new GameObject( "Gluon target" ) { NetworkMode = NetworkMode.Never, WorldPosition = EndPoint };
			_startFx = BeamEffect.WithoutWarp( MountedEffects.Attach( "gluon_beam_startup" + suffix, muzzle, mount ) );
			_beamFx = BeamEffect.WithoutWarp( MountedEffects.Attach( "gluon_beam_forward" + suffix, muzzle, mount ) );
			if ( _beamFx.IsValid() && _beamFx.GetComponentInChildren<SourceParticlePathConstraint>( true ) is { } path )
			{
				path.Start = muzzle;
				path.End = _tip;
			}
			_endFx = BeamEffect.WithoutWarp( MountedEffects.Attach( "gluon_beam_end" + suffix, _tip, mount ) );
			_core = MountedEffects.AddBeam( _tip, "sprites/laserbeam", mount );
		}
		_tip.WorldPosition = EndPoint;
		if ( _core.IsValid() ) MountedEffects.SetBeam( _core, muzzle.WorldPosition, EndPoint, 2.5f, 200, CoreColor );
	}

	void ClearBeam()
	{
		foreach ( var fx in new[] { _startFx, _beamFx, _endFx, _tip } )
			if ( fx.IsValid() ) fx.Destroy();
		_startFx = _beamFx = _endFx = _tip = _anchor = null;
		_core = null;
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Firing = false;
		_hum?.Stop( 0.1f );
		_wasFiring = false;
		ClearBeam();
		base.OnDisabled();
	}
}

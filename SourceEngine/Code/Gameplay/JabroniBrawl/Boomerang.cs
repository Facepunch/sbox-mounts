namespace Source1.JabroniBrawl;

public sealed class Boomerang : Weapon
{
	const string Raise = "raise";
	const string Hold = "hold";
	const string Throw = "throw";
	const string Lower = "lower";
	const string Redraw = "draw_freshboomerang";
	const float Speed = 3000;

	[Sync( SyncFlags.FromHost )] public bool Primed { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeUntil ReadyAt { get; set; }
	bool _lowThrow;
	bool _holding;
	bool _redrawing;
	TimeUntil _nextAction;

	internal override bool ShouldPlayIdle => !Primed && _nextAction <= 0;
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanPrimaryAttack() => !IsDeploying && !Primed && _nextAction <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && !Primed && _nextAction <= 0 && base.CanSecondaryAttack();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => Prime( false );
	public override void SecondaryAttack() => Prime( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Prime( bool lowThrow )
	{
		if ( !HasOwner || !IsActive || IsDeploying || Primed || _nextAction > 0 || !HasPrimaryAmmo() ) return;
		Primed = true;
		_lowThrow = lowThrow;
		_holding = false;
		ReadyAt = Duration( Raise, 0.4f );
		PresentClip( Raise );
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( !Primed ) return;
		if ( Input.Down( "reload" ) ) CancelThrow();
		else if ( ReadyAt <= 0 && !Input.Down( "attack1" ) && !Input.Down( "attack2" ) ) Release();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost ) return;
		if ( Primed && !_holding && ReadyAt <= 0 )
		{
			_holding = true;
			PresentClip( Hold );
		}
		if ( !_redrawing || _nextAction > 0 ) return;
		_redrawing = false;
		if ( !Inventory.IsValid() ) return;
		if ( !HasPrimaryAmmo() ) Inventory.Remove( this );
		else if ( IsActive ) PresentClip( Redraw, Duration( Redraw, 1.833f ) );
	}

	protected override bool OnHolstering( BaseInventoryItem next ) => !Primed && base.OnHolstering( next );

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) Primed = false;
		base.OnHolstered();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CancelThrow()
	{
		if ( !IsActive || !Primed ) return;
		Primed = false;
		PresentClip( Lower, Duration( Lower, 0.4f ) );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release()
	{
		if ( !IsActive || !HasOwner || !Primed || ReadyAt > 0 ) return;
		Primed = false;
		if ( !TakePrimaryAmmo() ) return;

		var aim = AimRay;
		var feet = Owner.WorldPosition + Vector3.Up * (Owner.CurrentHeight * 0.325f + 2);
		var start = _lowThrow ? feet : aim.Position;
		var target = _lowThrow
			? feet + aim.Forward.WithZ( 0 ).Normal * 18
			: aim.Project( 18 ) + Rotation.LookAt( aim.Forward ).Right * 8;
		var clear = Scene.Trace.Ray( start, target ).Size( BoomerangProjectile.Hull )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "projectile", "trigger" ).Run();
		var origin = clear.StartedSolid ? start : clear.EndPosition + clear.Normal * 0.03125f;
		var velocity = Owner.Velocity + (_lowThrow ? Vector3.Up * 320 : aim.Forward * 1200);
		var forward = velocity.LengthSquared > 0.001f ? velocity.Normal : aim.Forward;
		Projectile.Spawn<BoomerangProjectile>( Attacker, Mount.GameId, origin, forward * Speed,
			150, 450, BoomerangProjectile.FlightModel, weapon: this );
		_redrawing = true;
		PresentClip( Throw, Duration( Throw, 0.667f ), attack: true );
	}

	float Duration( string clip, float fallback ) => Setup.ViewModel is { } model && WeaponClips.Duration( model, clip ) is > 0 and var duration
		? duration : fallback;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentClip( string clip, float duration = 0, bool attack = false )
	{
		if ( duration > 0 )
		{
			_nextAction = duration;
			SetNextFire( duration );
		}
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( clip );
		if ( !attack ) return;
		if ( WeaponModel is WeaponWorldModel world ) world.OnAttack();
		TimeSinceShoot = 0;
		PostWeaponEvent( WeaponEvents.Attack );
	}
}

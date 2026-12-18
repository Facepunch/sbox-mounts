namespace Source1.JabroniBrawl;

public sealed class SatchelCharge : Weapon
{
	const int ActiveLimit = 16;
	const float ThrowSpeed = 500;
	const string SatchelModel = "models/jb/satchel_thrown.mdl";

	[Sync( SyncFlags.FromHost )] public bool HasCharges { get; private set; }
	TimeUntil _nextAction;
	bool _changingMode;

	internal override bool ShouldPlayIdle => !_changingMode || _nextAction <= 0;
	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool HasPrimaryAmmo() => HasCharges || base.HasPrimaryAmmo();
	public override bool HasSecondaryAmmo() => base.HasPrimaryAmmo();
	public override bool CanPrimaryAttack() => !IsDeploying && _nextAction <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && _nextAction <= 0 && base.CanSecondaryAttack();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => UseSatchel( false );
	public override void SecondaryAttack() => UseSatchel( true );

	IEnumerable<ThrownSatchel> Charges() => Scene.GetAllComponents<ThrownSatchel>()
		.Where( charge => charge.Weapon == this && charge.Attacker == Attacker );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void UseSatchel( bool throwAnother )
	{
		if ( !IsActive || IsDeploying || !HasOwner || _nextAction > 0 ) return;
		var charges = Charges().ToArray();
		if ( !throwAnother && charges.Length > 0 )
		{
			foreach ( var charge in charges )
				if ( charge.IsValid() ) charge.Detonate();

			HasCharges = false;
			PresentAction( "trigger", "special1", detonator: false, Duration( "trigger" ) );
			return;
		}

		if ( charges.Length >= ActiveLimit || !TakePrimaryAmmo() ) return;
		var aim = AimRay;
		var velocity = aim.Forward * ThrowSpeed + Owner.Velocity;
		var pose = Rotation.LookAt( aim.Forward ) * Rotation.FromYaw( 180 );
		Projectile.Spawn<ThrownSatchel>( Attacker, Mount.GameId, aim.Position, velocity, 220, 300, SatchelModel, weapon: this, rotation: pose );
		HasCharges = true;
		PresentAction( "draw_det", "single_shot", detonator: true, Duration( "draw_det" ) );
	}

	float Duration( string clip ) => Setup.ViewModel is { } model && WeaponClips.Duration( model, clip ) is > 0 and var time
		? time : 0.5f;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentAction( string clip, string sound, bool detonator, float duration )
	{
		_nextAction = duration;
		_changingMode = true;
		TimeSinceShoot = 0;
		SetNextFire( duration );

		if ( WeaponModel is SourceViewModel view )
		{
			SetDetonatorView( view, detonator );
			view.OnThrow( clip );
		}
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		Sounds.PlayWeaponSound( this, sound );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && HasCharges && !Charges().Any() ) HasCharges = false;
		if ( _changingMode && _nextAction > 0 ) return;
		var actionEnded = _changingMode;
		_changingMode = false;
		if ( !IsActive || WeaponModel is not SourceViewModel view ) return;
		if ( view.Draw == (HasCharges ? "draw_det" : "draw") && !(actionEnded && !HasCharges) ) return;
		SetDetonatorView( view, HasCharges );
		view.OnDeploy();
	}

	static void SetDetonatorView( SourceViewModel view, bool visible )
	{
		view.Idle = visible ? "idle01_det" : "idle01";
		view.Draw = visible ? "draw_det" : "draw";
	}

	protected override void OnDestroy()
	{
		if ( !Networking.IsHost || Scene.IsDestroyed ) return;
		foreach ( var charge in Scene.GetAllComponents<ThrownSatchel>().Where( charge => charge.Weapon == this ).ToArray() )
			charge.GameObject.Destroy();
	}
}

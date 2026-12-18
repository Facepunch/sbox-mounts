namespace Source1.JabroniBrawl;

public sealed class Displacer : Weapon
{
	const float ChargeTime = 1;
	const float CycleTime = 1.5f;
	const int ShotCost = 10;
	const int RelocateCost = 20;

	enum Shot { None, Orb, Relocate }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnChargeChanged ) )] Shot Charging { get; set; }
	TimeUntil _releaseAt;
	TimeUntil _nextBeep;
	TimeUntil _refire;
	GameObject _chargeEffect;

	public Displacer()
	{
		UsesClips = false;
		PrimaryDelay = SecondaryDelay = CycleTime;
	}

	internal override bool UseDefaultMuzzleFlash => false;
	internal override bool ShouldPlayIdle => Charging == Shot.None;

	public override bool HasPrimaryAmmo() => Ammo1 >= ShotCost;
	public override bool HasSecondaryAmmo() => Ammo1 >= RelocateCost;
	public override bool CanPrimaryAttack() => HasOwner && Charging == Shot.None && !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => HasOwner && Charging == Shot.None && !IsDeploying && base.CanSecondaryAttack();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => BeginCharge( false );
	public override void SecondaryAttack() => BeginCharge( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginCharge( bool relocate )
	{
		var cost = relocate ? RelocateCost : ShotCost;
		if ( !IsActive || !HasOwner || Charging != Shot.None || _refire > 0 || IsDeploying || Ammo1 < cost ) return;

		Charging = relocate ? Shot.Relocate : Shot.Orb;
		_releaseAt = ChargeTime;
		_refire = CycleTime;
		_nextBeep = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Charging == Shot.None || !IsActive ) return;

		if ( !Application.IsDedicatedServer && !_chargeEffect.IsValid() && WeaponModel is SourceViewModel view
			&& view.Renderer?.GetAttachmentObject( "muzzle" ) is { IsValid: true } attachment )
		{
			var effect = Charging == Shot.Relocate ? "jb_displacer_viewmodel_charge_alt" : "jb_displacer_viewmodel_charge";
			_chargeEffect = MountedEffects.Attach( effect, view.EffectAnchor( attachment ), Mount.GameId );
		}
		if ( !Networking.IsHost ) return;

		if ( _releaseAt <= 0 ) FireCharged();
		else if ( _nextBeep <= 0 )
		{
			_nextBeep = 0.25f;
			PlayBeep( Charging == Shot.Relocate );
		}
	}

	void FireCharged()
	{
		var relocate = Charging == Shot.Relocate;
		Charging = Shot.None;
		if ( Owner is not { IsValid: true } owner || !TakePrimaryAmmo( relocate ? RelocateCost : ShotCost ) ) return;

		var aim = owner.EyeTransform.ForwardRay;
		var rotation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 5 ) + rotation.Right * 8 - rotation.Up * 10;
		var clear = Scene.Trace.Ray( aim.Position, muzzle ).Size( Vector3.One * 6 )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run();
		var origin = clear.StartedSolid ? aim.Position : clear.EndPosition;
		var orb = Projectile.Spawn<DisplacerOrb>( Attacker, Mount.GameId, origin, aim.Forward * 750,
			150, 476, null, weapon: this );
		if ( relocate && orb.IsValid() ) orb.RelocateOwner();
		PresentRelease( relocate );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBeep( bool relocate )
	{
		if ( !Application.IsDedicatedServer ) Sounds.PlayWeaponSound( this, relocate ? "special2" : "special1" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentRelease( bool relocate )
	{
		SetNextFire( CycleTime - ChargeTime );
		TimeSinceShoot = 0;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( relocate ? "relocate" : "fire" );
		else WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	void OnChargeChanged( Shot previous, Shot next )
	{
		_chargeEffect?.Destroy();
		_chargeEffect = null;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) Charging = Shot.None;
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		_chargeEffect?.Destroy();
		base.OnDestroy();
	}
}

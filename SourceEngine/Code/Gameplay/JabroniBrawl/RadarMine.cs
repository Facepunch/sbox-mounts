namespace Source1.JabroniBrawl;

public sealed class RadarMine : Weapon
{
	internal const string SensorModel = "models/jb/radarsensor.mdl";
	const string ThrowClip = "Throw";
	const float ThrowSpeed = 1024;
	TimeUntil _nextThrow;

	internal override bool ShouldPlayIdle => _nextThrow <= 0;
	public override bool CanPrimaryAttack() => !IsDeploying && _nextThrow <= 0 && base.CanPrimaryAttack();
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => !IsDeploying && _nextThrow <= 0 && base.CanSecondaryAttack();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => Launch();
	public override void SecondaryAttack() => Launch();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch()
	{
		if ( !HasOwner || !IsActive || IsDeploying || _nextThrow > 0 || !TakePrimaryAmmo() ) return;
		var aim = AimRay;
		var rotation = Rotation.LookAt( aim.Forward ) * Rotation.FromYaw( 180 );
		Projectile.Spawn<RadarSensor>( Attacker, Mount.GameId, aim.Position, aim.Forward * ThrowSpeed,
			0, 0, SensorModel, weapon: this, rotation: rotation );
		var duration = Setup.ViewModel is { } model ? WeaponClips.Duration( model, ThrowClip ) : 0;
		PresentThrow( duration > 0 ? duration : 0.5f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentThrow( float duration )
	{
		_nextThrow = duration;
		SetNextFire( duration );
		TimeSinceShoot = 0;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( ThrowClip );
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
		if ( !Application.IsDedicatedServer && Sounds.Sound( "JB.Weapon.RadarMine.Single", Mount.GameId ) is { } sound )
			Sounds.PlayWeaponSound( this, sound );
	}
}

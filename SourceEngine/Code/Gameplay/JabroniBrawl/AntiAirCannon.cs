namespace Source1.JabroniBrawl;

public sealed class AntiAirCannon : Weapon
{
	const float Refire = 0.55f;
	TimeUntil _nextShot;

	public AntiAirCannon()
	{
		PrimaryDelay = Refire;
		UsesClips = false;
	}

	internal override float ScriptCycleTime( float cycle ) => Refire;
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => LaunchShell();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void LaunchShell()
	{
		if ( !IsActive || IsDeploying || _nextShot > 0 || Holder?.GameObject is not { IsValid: true } || !TakePrimaryAmmo() ) return;
		_nextShot = Refire;

		var aim = Owner.IsValid() ? Owner.EyeTransform.ForwardRay : AimRay;
		Projectile.Spawn<AntiAirShell>( Attacker, Mount.GameId, aim.Position, aim.Forward * 2800,
			30, 320, "models/weapons/w_missile_closed.mdl", weapon: this );
		PresentShot( aim.Forward );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentShot( Vector3 forward )
	{
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
		if ( Owner is not { IsProxy: false } player ) return;

		AntiAirRecoil.Apply( player, forward );
		KickView();
	}
}

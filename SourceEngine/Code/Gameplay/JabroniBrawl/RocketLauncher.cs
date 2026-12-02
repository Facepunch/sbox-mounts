namespace Source1.JabroniBrawl;

public sealed class RocketLauncher : Weapon
{
	const string RocketModel = "models/jb/rpg_rocket.mdl";
	const string FinalRocketModel = "models/jb/rpg_rocket_with_launcher.mdl";
	TimeUntil _nextRocket;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	internal override string SelectAttackClip( WeaponClips clips ) =>
		Ammo1 == 0 ? clips.LastShot ?? clips.Fire : clips.Fire;

	public override void PrimaryAttack() => Launch();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch()
	{
		if ( !IsActive || _nextRocket > 0 || Holder?.GameObject is not { IsValid: true } || !TakePrimaryAmmo() ) return;
		_nextRocket = PrimaryDelay;

		var aim = AimRay;
		var rotation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 18 ) + rotation.Right * 12 - rotation.Up * 5;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).Size( Vector3.One * 6 )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		Projectile.Spawn<LauncherRocket>( Attacker, Mount.GameId, origin, aim.Forward * 2800, 230, 230,
			Ammo1 == 0 ? FinalRocketModel : RocketModel, "jb_proj_rocket_trail", this );
		ShotEffects();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShotEffects()
	{
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
		if ( Owner is { IsProxy: false } ) KickView();
	}
}

public sealed class LauncherRocket : RocketProjectile
{
	protected override string FlightSound => "JB.Projectile.RocketLauncher.Flight";
	protected override string ExplosionSound => "JB.Projectile.Rocket.Explode";

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 6 );
}

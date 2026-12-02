namespace Source1.JabroniBrawl;

public class MelonBlunderbuss : Weapon
{
	const float Cycle = 0.15f;
	TimeUntil _nextLaunch;

	protected virtual float PrimaryLaunchSpeed => 2500;
	protected virtual float ProjectileDamage => 300;
	protected virtual float LaunchSpread => 0;

	public MelonBlunderbuss()
	{
		PrimaryDelay = SecondaryDelay = Cycle;
		PunchPitch = new( -20, -12 );
		PunchYaw = new( -13, 13 );
		PunchRoll = Vector2.Zero;
		PunchResponse = PunchResponses.AddImpulse;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	internal override string SelectAttackClip( WeaponClips clips ) => clips.Fire;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && base.CanSecondaryAttack();

	public override void PrimaryAttack() => FireMelon( false );
	public override void SecondaryAttack() => FireMelon( true );

	void FireMelon( bool slow )
	{
		SetNextFire( Cycle );
		Launch( slow );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( bool slow )
	{
		if ( !IsActive || IsDeploying || IsReloading || _nextLaunch > 0 || !Attacker.IsValid() || !TakePrimaryAmmo() ) return;
		_nextLaunch = Cycle;

		var aim = AimRay;
		var speed = slow ? MelonProjectile.SlowSpeed : PrimaryLaunchSpeed;
		var trail = slow ? MelonProjectile.SlowTrail : "jb_weapon_melongun_projectile_fast";
		var angles = new Angles( Game.Random.Float( 0, 360 ), Game.Random.Float( 0, 360 ), Game.Random.Float( 0, 360 ) );
		var direction = LaunchSpread > 0 ? aim.Forward + Game.Random.VectorInCube( LaunchSpread ) : aim.Forward;
		Projectile.Spawn<MelonProjectile>( Attacker, Mount.GameId, aim.Position, direction * speed, ProjectileDamage, 0,
			MelonProjectile.FlightModel, trail, this, angles.ToRotation() );
		ShowShot();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot()
	{
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
		if ( Owner is { IsProxy: false } ) KickView();
	}
}

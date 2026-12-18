namespace Source1.JabroniBrawl;

public sealed class QuadRocketLauncher : Weapon
{
	const float BarrageInterval = 0.1f;
	TimeUntil _nextLaunch;
	TimeUntil _nextBarrageRocket;
	bool _barrage;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		BeginLaunch( false );
	}

	public override void SecondaryAttack()
	{
		SetNextFire( SecondaryDelay );
		BeginLaunch( true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginLaunch( bool barrage )
	{
		if ( !IsActive || IsReloading || _barrage || _nextLaunch > 0 || Holder?.GameObject is not { IsValid: true } ) return;
		if ( !LaunchRocket( barrage ) ) return;
		_nextLaunch = barrage ? SecondaryDelay : PrimaryDelay;
		_barrage = barrage && Clip1 > 0;
		_nextBarrageRocket = BarrageInterval;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !_barrage || _nextBarrageRocket > 0 ) return;
		_barrage = IsActive && !IsReloading && LaunchRocket( true ) && Clip1 > 0;
		_nextBarrageRocket += BarrageInterval;
	}

	bool LaunchRocket( bool barrage )
	{
		if ( !TakePrimaryAmmo() ) return false;

		var aim = AimRay;
		var orientation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 18 ) + orientation.Right * 12;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "projectile" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		var launch = new Angles( -30, 0, 0 ).ToRotation();
		var rocket = Projectile.Spawn<QuadRocket>( Attacker, Mount.GameId, origin, (orientation * launch).Forward * 250,
			barrage ? 65 : 100, barrage ? 350 : 200, "models/rpgrocket.mdl", weapon: this, rotation: orientation );
		if ( rocket.IsValid() ) rocket.Barrage = barrage;
		PresentShot( barrage );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentShot( bool barrage )
	{
		TimeSinceShoot = 0;
		if ( barrage && WeaponModel is SourceViewModel view )
		{
			Sounds.PlayWeaponSound( this, "double_shot" );
			view.OnAlternateAttack();
		}
		else
		{
			OnShootEffects( new ShotEffect() );
		}
		if ( Owner is { IsProxy: false } ) KickView();
	}
}

namespace Source1.JabroniBrawl;

public sealed class Shuriken : Weapon
{
	const int PrimaryCount = 5;
	const float ThrowSpeed = 2000;
	const float SpeedVariance = 240;
	const float ThrowCone = 0.00873f;
	TimeUntil _nextThrow;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && base.CanSecondaryAttack();

	public override void PrimaryAttack() => Throw( false );
	public override void SecondaryAttack() => Throw( true );

	void Throw( bool single )
	{
		SetNextFire( single ? SecondaryDelay : PrimaryDelay );
		Launch( single );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( bool single )
	{
		if ( !IsActive || _nextThrow > 0 || Holder?.GameObject is not { IsValid: true } ) return;
		var count = System.Math.Min( Ammo1, single ? 1 : PrimaryCount );
		if ( count <= 0 || !TakePrimaryAmmo( count ) ) return;

		_nextThrow = single ? SecondaryDelay : PrimaryDelay;
		var aim = AimRay;
		var orientation = Rotation.LookAt( aim.Forward );
		for ( var i = 0; i < count; i++ )
		{
			var offset = BulletWeapon.SampleSpreadDisk() * (ThrowCone * Game.Random.Float( 0.25f, 1.25f ));
			var direction = (aim.Forward + orientation.Right * offset.x + orientation.Up * offset.y).Normal;
			var speed = ThrowSpeed - Game.Random.Float( 0, SpeedVariance );
			var angles = Rotation.LookAt( direction ).Angles();
			angles.roll += 10;
			var projectile = Projectile.Spawn<ThrownShuriken>( Attacker, Mount.GameId, aim.Position, direction * speed, 25, 0,
				"models/weapons/shuriken_projectile.mdl", weapon: this, rotation: angles.ToRotation() );
			if ( !projectile.IsValid() ) continue;
			projectile.FlightAngles = angles;
			projectile.PitchSpeed = Game.Random.Float( -300, 300 );
		}

		PresentThrow();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentThrow()
	{
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
	}
}

namespace Source1.Csgo;

[WeaponProjectile( Projectile.Kinds.CsgoDecoy )]
public sealed class DecoyProjectile : Css.Grenade
{
	protected override string BounceSound => "Flashbang.Bounce";

	SoundEvent _shot;
	float _cadence;
	int _burst;
	TimeUntil _next;
	TimeUntil? _end;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		var gun = Attacker?.GetComponent<BaseInventoryComponent>()?.Items.OfType<BulletWeapon>()
			.Where( w => w.IsValid() && w.AttackSound.IsValid() && MountContent.OfWeapon( w ) == MountName )
			.OrderBy( w => w.HoldType == "pistol" ).FirstOrDefault();
		_shot = gun?.AttackSound ?? Sounds.Sound( "Weapon_Glock.Single", MountName );
		_cadence = WeaponSetup.Of( gun )?.Data?.CycleTime ?? 0.15f;
	}

	protected override void Expire()
	{
		if ( _end is null )
		{
			if ( GetComponent<Rigidbody>() is { } body && body.Velocity.LengthSquared > 4 ) return;
			_end = 15f;
		}
		if ( _end.Value <= 0 )
		{
			Damage = 5;
			Radius = 80;
			Explode();
			return;
		}
		if ( _next > 0 ) return;
		if ( _shot.IsValid() ) PlayShot( _shot.ResourcePath );
		if ( _burst <= 0 ) _burst = Game.Random.Int( 2, 5 );
		_next = --_burst == 0 ? Game.Random.Float( 0.5f, 1.5f ) : _cadence;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayShot( string path )
	{
		if ( !Application.IsDedicatedServer && GameResource.Load<SoundEvent>( path ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}
}

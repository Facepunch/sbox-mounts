namespace Source1.BlackMesa;

/// <summary>weapon_hivehand: fires homing hornets, the alternate fire faster and wilder. Its hornets regenerate while it rests.</summary>
public sealed class Hivehand : Weapon
{
	const int MaxHornets = 8;
	const float RegenDelay = 0.5f;
	const float RegenTick = 0.2f;
	const float PrimaryCycle = 0.25f;
	const float AlternateCycle = 0.1f;
	TimeSince _lastShot;
	TimeUntil _nextRegen;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => CanPrimaryAttack();
	public override void PrimaryAttack() => Fire( false );
	public override void SecondaryAttack() => Fire( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Fire( bool rapid )
	{
		if ( !IsActive || !HasOwner || !TakePrimaryAmmo() ) return;
		var aim = AimRay;
		var spread = rapid ? 0.08f : 0.01f;
		var direction = (aim.Forward + Game.Random.VectorInSphere( spread )).Normal;
		Projectile.Spawn<Hornet>( Attacker, MountContent.OfWeapon( this ), aim.Position + aim.Forward * 18 + Rotation.LookAt( aim.Forward ).Down * 4, direction * 200,
			10, 0, "models/weapons/w_hornet.mdl", trail: rapid ? "grenade_hornet_trail_secondary" : "grenade_hornet_trail", weapon: this );
		_lastShot = 0;
		SetNextFire( rapid ? AlternateCycle : PrimaryCycle );
		Present( rapid );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Present( bool rapid )
	{
		TimeSinceShoot = 0;
		if ( WeaponModel is ViewModel view )
		{
			if ( rapid ) view.OnAlternateAttack( muzzleFlash: false );
			else view.OnAttack();
		}
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		Sounds.PlayWeaponSound( this, rapid ? "double_shot" : "single_shot" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !HasOwner || !Inventory.IsValid() || _lastShot < RegenDelay || _nextRegen > 0 ) return;
		_nextRegen = RegenTick;
		if ( PrimaryAmmoType is not null && Inventory.GetAmmo( PrimaryAmmoType ) < MaxHornets ) Inventory.GiveAmmo( PrimaryAmmoType, 1 );
	}
}

/// <summary>A hornet: accelerates to its top speed and steers toward the nearest living thing ahead of it.</summary>
public sealed class Hornet : Projectile
{
	const float TopSpeed = 800;
	const float Acceleration = 600;
	const float TrackDistance = 512;
	const float TrackDot = 0.2f;
	const float Turn = 0.12f;

	protected override float Lifetime => 5;
	protected override float TraceRadius => 4;
	protected override float MaxSpeedPerAxis => 4000;
	GameObject _target;
	SoundHandle _buzz;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		if ( _buzz is null && Sounds.Sound( "weapon_hivehand.Buzz", MountName ) is { } sound ) _buzz = Sound.Play( sound, WorldPosition );
		if ( _buzz is not null ) _buzz.Position = WorldPosition;
	}

	protected override void OnDestroy()
	{
		_buzz?.Stop( 0.1f );
		base.OnDestroy();
	}

	protected override void Steer()
	{
		var speed = System.Math.Min( TopSpeed, Velocity.Length + Acceleration * Time.Delta );
		var heading = Velocity.Normal;
		if ( !_target.IsValid() || IsDead( _target ) ) _target = FindTarget( heading );
		if ( _target.IsValid() )
		{
			var toward = (_target.WorldPosition + Vector3.Up * 40 - WorldPosition).Normal;
			heading = Vector3.Lerp( heading, toward, Turn ).Normal;
		}
		Velocity = heading * speed;
	}

	static bool IsDead( GameObject target ) => Npcs.HealthOf( target ) is { Health: <= 0 };

	GameObject FindTarget( Vector3 heading )
	{
		GameObject best = null;
		var bestDistance = TrackDistance * TrackDistance;
		foreach ( var candidate in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Select( x => x.GameObject )
			.Concat( Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ) ) )
		{
			if ( !candidate.IsValid() || candidate.IsDescendant( Attacker ) || Attacker.IsDescendant( candidate ) || IsDead( candidate ) ) continue;
			var offset = candidate.WorldPosition + Vector3.Up * 40 - WorldPosition;
			var distance = offset.LengthSquared;
			if ( distance > bestDistance || offset.Normal.Dot( heading ) < TrackDot ) continue;
			best = candidate;
			bestDistance = distance;
		}
		return best;
	}

	protected override void Hit( SceneTraceResult tr )
	{
		BeamEffect.Hurt( tr, Damage, Velocity.Normal, Attacker, Weapon.IsValid() ? Weapon.GameObject : GameObject );
		Detonate( tr.EndPosition, tr.Normal, MountName );
		GameObject.Destroy();
	}

	protected override void Expire()
	{
		Detonate( WorldPosition, -Velocity.Normal, MountName );
		base.Expire();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Detonate( Vector3 position, Vector3 normal, string mount )
	{
		BeamEffect.Particle( "grenade_hornet_detonate", position, normal, mount );
		BeamEffect.PlaySound( "weapon_hivehand.Burst", position, mount );
	}
}

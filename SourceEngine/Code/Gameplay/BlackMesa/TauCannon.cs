namespace Source1.BlackMesa;

/// <summary>
/// weapon_tau: attack1 fires a weak beam. Holding attack2 charges it, spending uranium, and releasing fires a stronger beam
/// that pushes the shooter back and passes through thin walls and bodies. Held too long it discharges into the shooter.
/// </summary>
public sealed class TauCannon : Weapon
{
	const float Range = 8192;
	const float UnderchargedDamage = 20;
	const float ChargedDamage = 120;
	const float OverchargeDamage = 25;
	const float FullChargeTime = 1.8f;
	const float OverchargeTime = 3.5f;
	const float DrainInterval = 0.15f;
	const int ShotAmmo = 2;
	const float PenetrationDepth = 48;
	const float MaxPush = 650;
	const float Cycle = 0.2f;
	[Sync( SyncFlags.FromHost )] public bool Charging { get; private set; }
	const string ViewMuzzle = "fire01";
	TimeSince _charge;
	TimeUntil _drain;
	bool _overcharged;
	SoundHandle _spin;
	GameObject _chargeFx;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => !Charging && CanPrimaryAttack();
	public override void PrimaryAttack() => Fire();
	public override void SecondaryAttack() => BeginCharge();

	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => [("spin", true), ("spin_weak", true)];
	internal override string SelectIdleClip( WeaponClips clips ) => Charging ? "spin" : null;

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Fire()
	{
		if ( !IsActive || !HasOwner || Charging || !HasPrimaryAmmo() ) return;
		TakePrimaryAmmo( ShotAmmo );
		Discharge( UnderchargedDamage, false, 0 );
		SetNextFire( Cycle );
		Present( false, "double_shot" );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginCharge()
	{
		if ( !IsActive || !HasOwner || Charging || !HasPrimaryAmmo() ) return;
		Charging = true;
		_overcharged = false;
		_charge = 0;
		_drain = DrainInterval;
		Spin( true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release()
	{
		if ( !Charging ) return;
		var fraction = System.Math.Clamp( _charge / FullChargeTime, 0, 1 );
		Charging = false;
		Spin( false );
		Discharge( float.Lerp( UnderchargedDamage, ChargedDamage, fraction ), true, fraction );
		SetNextFire( 0.5f );
		Present( true, "single_shot" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Charging && HasOwner && !IsProxy && !Input.Down( "attack2" ) ) Release();
		UpdateChargeEffect();
	}

	void UpdateChargeEffect()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !Charging || !IsActive )
		{
			if ( _chargeFx.IsValid() ) _chargeFx.Destroy();
			_chargeFx = null;
			return;
		}
		if ( _chargeFx.IsValid() || BeamEffect.Muzzle( WeaponModel, ViewMuzzle ) is not { IsValid: true } muzzle ) return;
		_chargeFx = MountedEffects.Attach( "tau_charge", muzzle, MountContent.OfWeapon( this ) );
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Charging = false;
		_spin?.Stop( 0.1f );
		_spin = null;
		if ( _chargeFx.IsValid() ) _chargeFx.Destroy();
		_chargeFx = null;
		base.OnDisabled();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !Charging ) return;
		if ( !IsActive || !HasOwner )
		{
			Charging = false;
			return;
		}
		if ( _charge >= OverchargeTime && !_overcharged )
		{
			_overcharged = true;
			Charging = false;
			Spin( false );
			Overcharge();
			return;
		}
		if ( _charge < FullChargeTime && _drain <= 0 )
		{
			_drain = DrainInterval;
			if ( !TakePrimaryAmmo() ) _charge = FullChargeTime;
		}
	}

	void Overcharge()
	{
		if ( Owner.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
			victim.OnDamage( new DamageInfo( OverchargeDamage, Attacker, GameObject ) { Position = Owner.WorldPosition } );
		SetNextFire( 1 );
		Burst( Owner.WorldPosition + Vector3.Up * 48 );
		PlayHost( "special3" );
	}

	/// <summary>Traces the beam, hurting what it meets and passing through thin cover when charged.</summary>
	void Discharge( float damage, bool penetrate, float fraction )
	{
		var aim = AimRay;
		var direction = aim.Forward;
		var position = aim.Position;
		var origin = position + direction * 16 + Rotation.LookAt( direction ).Down * 6;
		var remaining = damage;
		var from = origin;
		for ( var segment = 0; segment < 4 && remaining > 1; segment++ )
		{
			var hit = Scene.Trace.Ray( position, position + direction * Range ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
				.WithoutTags( "trigger", "projectile", "source1_sky" ).UseHitboxes().Run();
			ShowBeam( segment == 0, from, hit.EndPosition, penetrate );
			if ( !hit.Hit ) break;
			var hurt = BeamEffect.Hurt( hit, remaining, direction, Attacker, GameObject, remaining * 30 );
			Impact( hit.EndPosition, hit.Normal );
			if ( !penetrate ) break;
			var past = hit.EndPosition + direction * PenetrationDepth;
			var exit = Scene.Trace.Ray( past, hit.EndPosition ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run();
			if ( !hurt && !(exit.Hit && !exit.StartedSolid) ) break;
			position = hurt ? hit.EndPosition + direction * 4 : exit.EndPosition + direction * 2;
			from = position;
			remaining *= 0.7f;
		}
		if ( fraction > 0 && HasOwner )
			Owner.Body.Velocity -= direction * (MaxPush * fraction * (Owner.IsOnGround ? 0.6f : 1));
	}

	// The first segment leaves the muzzle as this machine draws it; later ones start where the beam came out of cover.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBeam( bool fromMuzzle, Vector3 start, Vector3 end, bool charged )
	{
		if ( Application.IsDedicatedServer ) return;
		var mount = MountContent.OfWeapon( this );
		var muzzle = fromMuzzle ? BeamEffect.Muzzle( WeaponModel, ViewMuzzle ) : null;
		if ( muzzle.IsValid() ) start = muzzle.WorldPosition;
		var direction = (end - start).Normal;
		var transform = new Transform( start, Rotation.LookAt( direction ) );
		var first = !IsProxy && WeaponModel is ViewModel;
		BeamEffect.WithoutWarp( MountedEffects.Spawn( first ? "tau_beam_view" : "tau_beam", transform, mount, end ) );
		if ( fromMuzzle ) BeamEffect.WithoutWarp( MountedEffects.Spawn( charged ? "tau_charge_fire" : "tau_fire", transform, mount ) );
		if ( charged ) BeamEffect.WithoutWarp( MountedEffects.Spawn( "tau_beam_balls", transform, mount, end ) );
		// A solid core along the trace, under the particles.
		BeamEffect.Draw( start, end, charged ? new Color( 1, 0.95f, 0.7f ) : new Color( 1, 0.75f, 0.25f ), charged ? 5 : 2.5f, charged ? 0.5f : 0.3f, mount );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position ) => BeamEffect.Particle( "tau_charge_explode", position, Vector3.Up, MountContent.OfWeapon( this ) );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Spin( bool on )
	{
		_spin?.Stop( 0.1f );
		_spin = null;
		if ( on && Sounds.WeaponSound( this, "special1" ) is { } sound ) _spin = Sounds.PlayWeaponSound( this, sound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Impact( Vector3 position, Vector3 normal ) => BeamEffect.Particle( "tau_spark", position, normal, MountContent.OfWeapon( this ) );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Present( bool charged, string sound )
	{
		TimeSinceShoot = 0;
		if ( WeaponModel is ViewModel view )
		{
			if ( charged ) view.OnAlternateAttack( null, false );
			else view.OnAttack();
		}
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		Sounds.PlayWeaponSound( this, sound );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayHost( string role ) => Sounds.PlayWeaponSound( this, role );
}

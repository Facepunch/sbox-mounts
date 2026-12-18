namespace Source1.JabroniBrawl;

public abstract class GrenadeWeapon : Weapon
{
	const float RollSpeed = 300;
	const float HullSize = 4;
	const float PullbackPlaybackRate = 3;

	protected abstract string Pullback { get; }
	protected abstract string Throw { get; }
	protected virtual string SecondaryThrow => Throw;
	protected abstract float FuseTime { get; }
	protected abstract float ThrowSpeed { get; }
	protected abstract float BlastRadius { get; }
	protected virtual float BlastDamage => Setup.Data?.ScriptDamage ?? 150;
	protected virtual bool CooksFuse => false;
	protected virtual float? SecondaryFuseTime => null;
	protected virtual bool HasSecondary => true;
	protected virtual bool CanRoll => false;
	protected virtual float RollHeight => 0;
	protected virtual float SpinScale => 0.2f;
	protected virtual float? SecondaryThrowSpeed => null;
	protected virtual float ReleaseDelay( string clip, float duration ) => 0;

	[Sync( SyncFlags.FromHost )] bool Primed { get; set; }
	[Sync( SyncFlags.FromHost )] protected bool SecondaryPrimed { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeUntil ReadyAt { get; set; }
	TimeUntil? _redrawAt;
	TimeUntil? _launchAt;

	internal override float ThrowClipRate( string clip ) => clip == Pullback ? PullbackPlaybackRate : 1;
	internal override bool ShouldPlayIdle => !Primed && !_redrawAt.HasValue;
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanPrimaryAttack() => CanPrime && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => HasSecondary && CanPrime && base.CanSecondaryAttack();
	bool CanPrime => !IsDeploying && !Primed && !_redrawAt.HasValue;
	bool IsCooking => CooksFuse && (!SecondaryPrimed || !SecondaryFuseTime.HasValue);

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => Prime( false );
	public override void SecondaryAttack() => Prime( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Prime( bool secondary )
	{
		if ( !IsActive || !CanPrime || !HasPrimaryAmmo() || (secondary && !HasSecondary) ) return;
		Primed = true;
		SecondaryPrimed = secondary;
		ReadyAt = ClipDuration( Pullback, 0.7f ) / PullbackPlaybackRate;
		PlayPullback();
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( Primed && ReadyAt <= 0 && !Input.Down( "attack1" ) && !Input.Down( "attack2" ) ) Release();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost ) return;
		if ( Primed && IsCooking && ReadyAt <= -FuseTime ) Launch( expired: true );
		if ( _launchAt is { } launch && launch <= 0 )
		{
			_launchAt = null;
			ThrowProjectile( expired: false );
		}
		if ( _redrawAt is not { } redraw || redraw > 0 ) return;
		_redrawAt = null;
		if ( !Inventory.IsValid() ) return;
		if ( !HasPrimaryAmmo() ) Inventory.Remove( this );
		else if ( IsActive ) Redraw();
	}

	protected override bool OnHolstering( BaseInventoryItem next ) => !Primed && base.OnHolstering( next );

	protected override void OnHolstered()
	{
		// Forced drops can bypass OnHolstering.
		if ( Networking.IsHost )
		{
			Primed = false;
			_launchAt = null;
		}
		base.OnHolstered();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release()
	{
		if ( IsActive && Primed && ReadyAt <= 0 ) Launch( expired: IsCooking && ReadyAt <= -FuseTime );
	}

	void Launch( bool expired )
	{
		Primed = false;
		if ( !HasPrimaryAmmo() ) return;

		var clip = SecondaryPrimed ? SecondaryThrow : Throw;
		var duration = ClipDuration( clip, 0.5f );
		var delay = expired ? 0 : ReleaseDelay( clip, duration );
		if ( delay > 0 ) _launchAt = delay;
		else ThrowProjectile( expired );
		_redrawAt = duration;
		PlayRelease( clip, duration );
	}

	void ThrowProjectile( bool expired )
	{
		if ( !TakePrimaryAmmo() ) return;

		var aim = AimRay;
		var roll = (SecondaryPrimed && CanRoll) || expired;
		var facing = aim.Forward.WithZ( 0 ).Normal;
		var center = Owner.IsValid() ? Owner.WorldPosition + Vector3.Up * (Owner.CurrentHeight * RollHeight + 2) : aim.Position;
		var direction = roll ? RollDirection( center, facing ) : aim.Forward + Vector3.Up * 0.1f;
		var target = roll ? center + direction * 18 : aim.Position + aim.Forward * 18 + Rotation.LookAt( aim.Forward ).Right * 8;
		var trace = Scene.Trace.Ray( aim.Position, target ).Size( Vector3.One * HullSize )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "projectile", "trigger" ).Run();
		var origin = trace.StartedSolid ? aim.Position : trace.EndPosition + (trace.Hit ? trace.Normal * 0.03125f : Vector3.Zero);
		var speed = roll ? RollSpeed : (SecondaryPrimed ? SecondaryThrowSpeed : null) ?? ThrowSpeed;
		var velocity = (Owner.IsValid() ? Owner.Velocity : Vector3.Zero) + direction * speed;
		var spin = roll ? new Angles( 0, 0, 320 ) : new Angles( 600, Game.Random.Int( -1200, 1200 ), 0 );
		var angles = roll ? new Angles( 0, Rotation.LookAt( facing ).Yaw(), -90 ) : default;
		var projectile = SpawnGrenade( origin, velocity, angles.ToRotation() );
		if ( projectile.IsValid() )
		{
			projectile.Fuse = IsCooking
				? ((float)ReadyAt + FuseTime).Clamp( 0, FuseTime )
				: (SecondaryPrimed ? SecondaryFuseTime : null) ?? FuseTime;
			projectile.FlightAngles = angles;
			projectile.SpinRate = spin * SpinScale;
		}
	}

	protected abstract ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation );

	protected T SpawnGrenade<T>( Vector3 origin, Vector3 velocity, Rotation rotation, string model ) where T : ThrownGrenade, new()
		=> Projectile.Spawn<T>( Attacker, Mount.GameId, origin, velocity, BlastDamage, BlastRadius, model, weapon: this, rotation: rotation );

	Vector3 RollDirection( Vector3 feet, Vector3 facing )
	{
		var floor = Scene.Trace.Ray( feet, feet + Vector3.Down * 16 )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).Run();
		return floor.Hit ? (facing - floor.Normal * facing.Dot( floor.Normal )).Normal : facing;
	}

	float ClipDuration( string clip, float fallback ) => Setup.ViewModel is { } model && WeaponClips.Duration( model, clip ) is > 0 and var duration
		? duration : fallback;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPullback() => (WeaponModel as SourceViewModel)?.OnThrow( Pullback );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayRelease( string clip, float duration )
	{
		SetNextFire( duration + DeployTime );
		TimeSinceShoot = 0;
		(WeaponModel as SourceViewModel)?.OnThrow( clip );
		if ( WeaponModel is WeaponWorldModel world ) world.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
		if ( !IsProxy ) KickView();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Redraw() => WeaponModel?.OnDeploy();
}

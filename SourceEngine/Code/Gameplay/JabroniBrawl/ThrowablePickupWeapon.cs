namespace Source1.JabroniBrawl;

public abstract class ThrowablePickupWeapon : Weapon
{
	const float DropDelay = 1;
	const float ThrowRate = 0.5f;
	const float ChargeTime = 3;
	const float MinimumSpeed = 500;
	const float MaximumSpeed = 1500;
	protected virtual string WindupClip => null;
	protected virtual void PlayThrowVoice() { }

	[Sync( SyncFlags.FromHost )] public bool Charging { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeUntil ReleaseAt { get; set; }

	TimeUntil _nextAttack;

	protected ThrowablePickupWeapon()
	{
		UsesClips = false;
		PrimaryDelay = DropDelay;
		SecondaryDelay = ThrowRate;
		PrimaryAutomatic = true;
		SecondaryAutomatic = false;
	}

	internal override bool ShouldPlayIdle => !Charging;
	internal override bool UseDefaultMuzzleFlash => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanPrimaryAttack() => !IsDeploying && !Charging && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && !Charging && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( DropDelay );
		Drop();
	}

	public override void SecondaryAttack() => BeginCharge();

	protected override void OnControl()
	{
		base.OnControl();
		if ( Charging && ReleaseAt <= 0 && !Input.Down( "attack1" ) && !Input.Down( "attack2" ) )
			Release();
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) Charging = false;
		base.OnHolstered();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Drop()
	{
		if ( ReadyToThrow() && !Charging ) Throw( MinimumSpeed, charged: false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginCharge()
	{
		if ( !ReadyToThrow() || Charging || !HasPrimaryAmmo() ) return;
		var delay = 0f;
		if ( WindupClip is { } clip )
		{
			var duration = Setup.ViewModel is { } model ? WeaponClips.Duration( model, clip ) : 0;
			delay = duration > 0 ? duration * ThrowRate : ThrowRate;
		}
		Charging = true;
		ReleaseAt = delay;
		PresentWindup( delay );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release()
	{
		if ( !ReadyToThrow() || !Charging || ReleaseAt > 0 ) return;
		var fraction = System.Math.Clamp( -(float)ReleaseAt / ChargeTime, 0, 1 );
		Charging = false;
		Throw( float.Lerp( MinimumSpeed, MaximumSpeed, fraction ), charged: true );
	}

	bool ReadyToThrow() => IsActive && !IsDeploying && _nextAttack <= 0 && Attacker.IsValid();

	void Throw( float speed, bool charged )
	{
		if ( !TakePrimaryAmmo() ) return;

		var aim = AimRay;
		var orientation = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 18 ) + orientation.Right * 8;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).Size( Vector3.One * 6 )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "projectile", "trigger" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		var velocity = Sandbox.Npcs.BaseNpc.GetVelocity( Attacker ) + (aim.Forward + Vector3.Up * 0.1f) * speed;
		SpawnPickup( origin, velocity );

		var clip = ThrowClip( charged, !HasPrimaryAmmo() );
		var delay = charged ? ThrowRate : DropDelay;
		_nextAttack = delay;
		PresentThrow( clip, delay );
	}

	protected abstract void SpawnPickup( Vector3 origin, Vector3 velocity );
	protected abstract string ThrowClip( bool charged, bool empty );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentWindup( float delay )
	{
		SetNextFire( delay );
		if ( WindupClip is { } clip ) (WeaponModel as SourceViewModel)?.OnThrow( clip );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentThrow( string clip, float delay )
	{
		SetNextFire( delay );
		(WeaponModel as SourceViewModel)?.OnThrow( clip );
		TimeSinceShoot = 0;
		PlayThrowVoice();
		PostWeaponEvent( WeaponEvents.Attack );
	}
}

namespace Source1.JabroniBrawl;

public sealed class HornetGun : Weapon
{
	const float RapidCycle = 0.05f;
	const float RechargePause = 0.6f;
	const float RechargeCycle = 0.06f;

	bool _nextLeft;
	bool _shotLeft;
	bool _shotRapid;
	TimeUntil _nextShot;
	TimeUntil _nextRecharge;

	public HornetGun()
	{
		PrimaryDelay = 0.125f;
		SecondaryDelay = RapidCycle;
		PrimaryAutomatic = SecondaryAutomatic = true;
		UsesClips = false;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0 && HasPrimaryAmmo();
	public override void PrimaryAttack() => Fire( false );
	public override void SecondaryAttack() => Fire( true );

	internal override bool UseDefaultMuzzleFlash => false;
	internal override string WorldMuzzleAttachment => MuzzleAttachment( _shotLeft );
	static string MuzzleAttachment( bool left ) => left ? "muzzle1" : "muzzle";

	internal override string SelectAttackClip( WeaponClips clips )
		=> _shotRapid ? (_shotLeft ? "fireL_fast" : "fireR_fast") : (_shotLeft ? "fireL" : "fireR");

	void Fire( bool rapid )
	{
		SetNextFire( rapid ? RapidCycle : PrimaryDelay );
		Launch( rapid );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( bool rapid )
	{
		if ( !IsActive || IsDeploying || _nextShot > 0 || !Attacker.IsValid() || !TakePrimaryAmmo() ) return;
		_nextShot = rapid ? RapidCycle : PrimaryDelay;
		_nextRecharge = RechargePause;

		var left = _nextLeft;
		_nextLeft = !left;
		var aim = AimRay;
		var basis = Rotation.LookAt( aim.Forward );
		var muzzle = aim.Project( 5 ) + basis.Right * (left ? -8 : 8) - basis.Up * 10;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "projectile" ).Run();
		var origin = clearance.StartedSolid ? aim.Position : clearance.EndPosition;
		var speed = rapid ? 1200 : 300;
		var damage = Setup.Data?.ScriptDamage ?? 10;

		PresentShot( left, rapid );
		Projectile.Spawn<FiredHornet>( Attacker, Mount.GameId, origin, aim.Forward * speed, damage, 0,
			"models/weapons/w_hornet.mdl", null, this, rotation: null, spin: null, launchAttachment: MuzzleAttachment( left ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentShot( bool left, bool rapid )
	{
		_shotLeft = left;
		_shotRapid = rapid;
		TimeSinceShoot = 0;
		OnShootEffects( new ShotEffect() );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsHeld || _nextRecharge > 0 || PrimaryAmmoType is null ) return;

		// Checking the base inventory keeps regeneration out of Sandbox's pickup notifications.
		if ( Holder?.GameObject?.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		if ( inventory.GetAmmo( PrimaryAmmoType ) >= MaxReserveAmmo ) return;
		inventory.GiveAmmo( PrimaryAmmoType, 1 );
		_nextRecharge = RechargeCycle;
	}
}

using GoldSrc.HalfLife;

namespace GoldSrc.SvenCoop;

[Title( "M16" ), Category( "Sven Co-op" )]
[WeaponPickup( "m16a2", "556", 600, WeaponBucket.Primary, 4, EntityName = "weapon_m16", PickupModel = "w_m16", SelectionBucket = 2,
	Weight = 25, Mount = "svencoop" )]
public sealed class M16 : BulletWeapon
{
	const int BurstSize = 3;
	const float ShotInterval = 0.07f;
	const float LauncherLoadTime = 1.5f;
	const float LauncherFireTime = 0.8f;
	const string GrenadeModel = "mount://svencoop/svencoop/models/grenade.mdl.vmdl";

	// The chamber is independent of the rifle magazine and its reload.
	[Property, Hide, Sync( SyncFlags.FromHost )] public bool GrenadeLoaded { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil LauncherReady { get; set; }

	int _burstRemaining;
	TimeUntil _nextRound;

	internal override string WorldModelPath => "models/p_m16.mdl";
	internal override Vector3 WorldMuzzleOffset( bool hd ) => new( 31.5f, 3.25f, 4.5f );
	internal override int PlayerMuzzleFlash => 21;
	internal override int FreshPickupRounds => 60;
	internal override Vector2 PelletSpread => Vector2.One * (Owner switch
	{
		{ } player when player.Velocity.LengthSquared > 0 => 0.05234f,
		{ IsDucking: true } => 0.02618f,
		_ => 0.03490f
	});
	internal override string ShotSequence => Game.Random.Int( 0, 1 ) == 0 ? "shoot_1" : "shoot_2";
	internal override string ShotSound => "weapons/m16_single.wav";
	internal override string ReloadSequence => "reload_m16";
	internal override (string Name, float? Delay) IdleAnimation =>
		(Game.Random.Int( 0, 1 ) == 0 ? "fidget" : "idle", Game.Random.Float( 10, 15 ));

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		ClipMaxSize = 30;
		DeployTime = 0.833f;
		PrimaryDelay = 0.5f;
		SecondaryDelay = LauncherFireTime;
		PrimaryAutomatic = true;
		ReloadTime = 3;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 15, Range = 8192, Radius = 0 };
	}

	internal override void BindAmmoTypes()
	{
		base.BindAmmoTypes();
		SecondaryAmmoType ??= GameResource.Load<BaseAmmoResource>( $"mount://svencoop/{Rifle.GrenadeAmmoPath}" );
	}

	bool LauncherBusy => LauncherReady > 0;
	bool Underwater => Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid();

	public override bool CanPrimaryAttack() => !LauncherBusy && _burstRemaining == 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !LauncherBusy && _burstRemaining == 0 && base.CanSecondaryAttack();
	public override bool CanReload() => !LauncherBusy && _burstRemaining == 0 && base.CanReload();
	public override bool HasSecondaryAmmo() => GrenadeLoaded || base.HasSecondaryAmmo();

	public override void PrimaryAttack()
	{
		if ( LauncherBusy || _burstRemaining > 0 ) return;
		if ( Underwater )
		{
			SetNextPrimaryFire( 0.15f );
			PlaySample( "weapons/357_cock1.wav" );
			return;
		}

		_burstRemaining = IsHeld ? System.Math.Min( BurstSize, Clip1 ) : 1;
		if ( _burstRemaining <= 0 ) return;
		SetNextPrimaryFire( PrimaryDelay );
		FireRound();
	}

	protected override void Think()
	{
		if ( _burstRemaining > 0 && _nextRound <= 0 ) FireRound();
		base.Think();
	}

	void FireRound()
	{
		_burstRemaining--;
		_nextRound = ShotInterval;
		base.PrimaryAttack();
	}

	protected override void OnHolstered()
	{
		_burstRemaining = 0;
		base.OnHolstered();
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) EjectShells( 1, false, "models/saw_shell.mdl" );
	}

	public override void SecondaryAttack() => UseLauncher();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void UseLauncher()
	{
		if ( !IsActive || !Owner.IsValid() || IsReloading || LauncherBusy ) return;
		if ( Underwater )
		{
			LauncherReady = 0.15f;
			return;
		}

		if ( !GrenadeLoaded )
		{
			if ( Inventory.TakeAmmo( SecondaryAmmoType, 1 ) != 1 ) return;
			GrenadeLoaded = true;
			LauncherReady = LauncherLoadTime;
			ShowLauncherAction( true );
			return;
		}

		GrenadeLoaded = false;
		LauncherReady = LauncherFireTime;
		var aim = OffsetLaunchRay( new Vector3( 16, 0, -6 ) );
		NpcProjectile.Fire<ContactGrenade>( Owner.GameObject, GrenadeModel, 100, null, aim.Position, aim.Forward, 1000 );
		ShowLauncherAction( false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowLauncherAction( bool loading )
	{
		var duration = loading ? LauncherLoadTime : LauncherFireTime;
		if ( !IsProxy ) SetNextFire( duration );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( loading ? "reload_m203" : "launch", idleAfter: loading ? null : 5 );
		PlaySample( loading ? "weapons/gl_reload.wav" : "weapons/glauncher.wav" );
		if ( loading ) return;
		ShowPlayerMuzzleFlash();
		if ( !IsProxy && Owner is { ThirdPerson: false } )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( -10, 0, 0 ) );
		PostWeaponEvent( WeaponEvents.Attack );
	}
}

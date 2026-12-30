using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Spore Launcher" ), Category( "Opposing Force" )]
[WeaponPickup( "spore_launcher", SporeLauncher.AmmoPool, 20, WeaponBucket.Explosive, 6, ClassName = "sporelauncher", Mount = "opfor", SelectionBucket = 6, Weight = 20 )]
public sealed class SporeLauncher : ProjectileWeapon
{
	internal const string AmmoPool = "spores";
	private TimeUntil _nextSpore;
	private TimeUntil? _firstInsert;

	internal override string ShotSequence => "fire";
	internal override float? IdleAfterShot => 0.5f;
	internal override string ReloadSequence => "reload_reach";
	internal override float IdleAfterReloadStart => 0.66f;
	internal override string DeploySequence => "draw1";
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Float() switch
	{
		<= 0.75f => ("idle", 2),
		<= 0.95f => ("fidget", 4),
		_ => ("idle2", 4)
	};

	internal override void Configure()
	{
		HoldType = WeaponHolds.Shotgun;
		ClipMaxSize = 5;
		PrimaryDelay = SecondaryDelay = 0.5f;
		SecondaryAutomatic = true;
		IncrementalReloading = true;
		ReloadStartTime = 1.66f;
		ReloadTime = 1;
	}

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();
	public override void SecondaryAttack() => LaunchLob( AimRay );

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchLob( Ray ray ) => TryLaunch( ray, r => ReleaseSpore( r, true ), secondary: true );

	internal override bool Release( Ray ray ) => ReleaseSpore( ray, false );

	private bool ReleaseSpore( Ray ray, bool lob )
	{
		if ( _nextSpore > 0 || ray.Forward.IsNearlyZero() ) return false;
		var aim = Rotation.LookAt( ray.Forward );
		var eye = Owner.EyePosition;
		var muzzle = eye + aim.Forward * 16 + aim.Right * 8 - aim.Up * 8;
		var clearance = Scene.Trace.Ray( eye, muzzle ).IgnoreGameObjectHierarchy( Owner.GameObject ).Run();
		var projectile = SporeProjectile.Launch( Owner.GameObject, clearance.EndPosition, aim.Forward, lob );
		if ( lob ) projectile.Velocity += Owner.Velocity;
		_nextSpore = 0.5f;
		ContentMount?.NpcAudio.Emit( lob ? "weapons/splauncher_altfire.wav" : "weapons/splauncher_fire.wav", eye );
		return true;
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		_firstInsert = 0.66f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _firstInsert is not { } deadline || deadline > 0 ) return;
		_firstInsert = null;
		if ( IsActive && IsReloading ) PlayInsert();
	}

	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		if ( Clip1 < ReloadFillTarget && Ammo1 > 0 ) PlayInsert();
	}

	private void PlayInsert()
	{
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "reload_load" );
		PlaySample( "weapons/splauncher_reload.wav", 0.7f );
	}

	protected override void OnReloadFinished()
	{
		_firstInsert = null;
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "reload_aim", idleAfter: 0.83f );
	}

	protected override void OnHolstered()
	{
		_firstInsert = null;
		base.OnHolstered();
	}
}

using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "M40A1" ), Category( "Opposing Force" )]
[WeaponPickup( "m40a1", SniperRifle.AmmoPool, 15, WeaponBucket.ShotgunOrPrecision, 3, ClassName = "sniperrifle", Mount = "opfor", SelectionBucket = 5, Weight = 10 )]
public sealed class SniperRifle : OpposingForceRifle
{
	internal const string AmmoPool = "762";
	internal const int MagazineSize = 5;
	private const float MagazineTime = 2.324f;
	private const float EmptyReloadTime = 4.102f;
	private TimeUntil? _toggleZoomAt;

	internal override float ZoomFieldOfView => 18;
	internal override int PlayerMuzzleFlash => 40;
	internal override Vector2 PelletSpread => Vector2.Zero;
	internal override string ShotSequence => Clip1 == 0 ? "firelastround" : "fire";
	internal override string ShotSound => "weapons/sniper_fire.wav";
	internal override string ReloadSequence => Clip1 == 0 ? "reload1" : "reload3";
	internal override float IdleAfterReloadStart => Clip1 == 0 ? EmptyReloadTime : MagazineTime;
	internal override (string Name, float? Delay) IdleAnimation => (Clip1 == 0 ? "slowidle2" : "slowidle", 4.348f);
	internal override float? IdleAfterShot => ShotCadence;
	private static float ShotCadence => Networking.MaxPlayers > 1 ? 1 : 2;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		PrimaryAutomatic = false;
		ClipMaxSize = MagazineSize;
		PrimaryDelay = 2;
		SecondaryDelay = 0.5f;
		ReloadTime = MagazineTime;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 100, Range = 8192, Radius = 0 };
	}

	public override void PrimaryAttack()
	{
		if ( BelowSurface() ) return;
		base.PrimaryAttack();
		SetNextPrimaryFire( ShotCadence );
	}

	public override void SecondaryAttack()
	{
		_toggleZoomAt = 0.1f;
		PlaySample( "weapons/sniper_zoom.wav" );
		SetNextSecondaryFire( 0.5f );
	}

	protected override void OnReloadStarted()
	{
		_toggleZoomAt = null;
		if ( Clip1 == 0 ) ScheduleReloadFinish( "reload2", MagazineTime, EmptyReloadTime );
		base.OnReloadStarted();
	}

	protected override void Think()
	{
		base.Think();
		if ( _toggleZoomAt is not { } due || due > 0 ) return;
		_toggleZoomAt = null;
		Zoomed = !Zoomed;
	}

	protected override void OnHolstered()
	{
		_toggleZoomAt = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is { } renderer )
			renderer.RenderOptions.Overlay = !Zoomed;
	}
}

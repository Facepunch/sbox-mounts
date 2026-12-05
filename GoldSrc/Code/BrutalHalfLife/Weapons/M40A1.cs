using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "M40A1 Sniper Rifle" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "m40a1", "m40a1", 20, WeaponBucket.ShotgunOrPrecision, 4, ClassName = "sniperrifle", PickupModel = "w_weapon", SelectionBucket = 5, Weight = 25, Mount = "bhl" )]
public sealed class M40A1 : BrutalFirearm
{
	bool _deployedBefore;
	TimeUntil? _ejectCasing;

	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? "M40A1_DEPLOY" : "M40A1_FIRST_DEPLOY";
	internal override string ShotSequence => Clip1 == 0 ? "M40A1_FIRE_LAST" : "M40A1_FIRE";
	internal override string ShotSound => "weapons/sniper_fire.wav";
	internal override float? IdleAfterShot => 3;
	internal override string ReloadSequence => Clip1 == 0 ? "M40A1_RELOAD_EMPTY" : "M40A1_RELOAD";
	internal override float IdleAfterReloadStart => 4;
	internal override (string Name, float? Delay) IdleAnimation =>
		(Clip1 == 0 ? "M40A1_IDLE_EMPTY" : "M40A1_IDLE", null);
	internal override float ZoomFieldOfView => 19;
	internal override int PlayerMuzzleFlash => 11;
	internal override Vector2 PelletSpread => Vector2.One * (Zoomed || Owner is { IsDucking: true } ? 0.00873f : 0.03490f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		ClipMaxSize = 5;
		PrimaryDelay = 1.25f;
		PrimaryAutomatic = false;
		SecondaryDelay = 0.55f;
		ReloadTime = 0.9f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 95, Range = 18192, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 24 );

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.87f : 1;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		_ejectCasing = null;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "legs", 2 );
		ApplyScope();
	}

	public override bool CanSecondaryAttack() => (Zoomed || Owner is { IsOnGround: true }) && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		base.SecondaryAttack();
		ApplyScope();
		PlaySample( "weapons/sniper_zoom.wav", pitch: Game.Random.Int( 94, 106 ) * 0.01f, attenuation: 0.8f );
	}

	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	protected override void OnReloadStarted()
	{
		var wasZoomed = Zoomed;
		base.OnReloadStarted();
		// The magazine refills at 0.9 seconds, but the reload presentation keeps both triggers locked longer.
		SetNextFire( Clip1 == 0 ? 3.2f : 2.3f );
		ApplyScope();
		if ( wasZoomed ) PlaySample( "weapons/sniper_zoom.wav" );
	}

	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}
		PlaySample( "weapons/357_cock1.wav", 0.8f, attenuation: 0.8f );
		SetNextPrimaryFire( 0.4f );
	}

	void ApplyScope()
	{
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is { } renderer )
			renderer.RenderOptions.Overlay = !Zoomed;
	}

	internal override void OnViewSequenceEvent( Mdl.Event animationEvent, SkinnedModelRenderer renderer )
	{
		if ( !Zoomed && animationEvent.Index == 5189 && renderer.GetAttachment( "attachment1" ) is { } muzzle )
			StudioSequenceEvents.ShowMuzzleFlash( ContentMount, renderer, muzzle, PlayerMuzzleFlash );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents && !Application.IsDedicatedServer )
			_ejectCasing = Clip1 == 0 ? 34f / 40 : 18f / 40;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _ejectCasing is not { } due || due > 0 ) return;
		_ejectCasing = null;
		EjectShells( 1, false, "models/shells.mdl", bodyGroup: 2 );
	}
}

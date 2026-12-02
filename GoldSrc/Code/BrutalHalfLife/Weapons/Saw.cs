using System;
using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "SAW" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "saw", "saw", 250, WeaponBucket.Primary, 8, ClassName = "m249", PickupModel = "w_weapon", SelectionBucket = 5, Weight = 20, Mount = "bhl" )]
public sealed class Saw : BrutalFirearm
{
	const float OpenBeltTime = 1.25f;
	const float CloseBeltTime = 2.2f;
	bool _deployedBefore;
	int _clipBeforeReload;

	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? "SAW_DEPLOY" : "SAW_FIRSTDEPLOY";
	internal override string ReloadSequence => "SAW_RELOAD1";
	internal override float IdleAfterReloadStart => OpenBeltTime;
	internal override string ShotSequence => Clip1 == 0 ? "SAW_FIRE_EMPTY" : $"SAW_FIRE{Game.Random.Int( 1, 3 )}";
	internal override string ShotSound => IsProxy || Owner is { ThirdPerson: true } ? "weapons/saw_fire_w.wav" : "weapons/saw_fire.wav";
	internal override float? IdleAfterShot => Game.Random.Float( 5, 10 );
	internal override (string Name, float? Delay) IdleAnimation =>
		(Game.Random.Int( 1, 2 ) == 1 ? "SAW_IDLE1" : "SAW_IDLE2", Game.Random.Float( 10, 15 ));
	internal override int PlayerMuzzleFlash => 50;
	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.06976f : 0.08716f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		ClipMaxSize = 100;
		PrimaryDelay = 0.06f;
		PrimaryAutomatic = true;
		ReloadTime = OpenBeltTime;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 13, Range = 8192, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 10 );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Clip1 < 0 ) Clip1 = 50;
		return base.OnAdding( inventory );
	}

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.67f : 1.83f;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
		UpdateBelt();
	}

	public override bool CanSecondaryAttack() => false;
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	protected override void OnReloadStarted()
	{
		_clipBeforeReload = Clip1;
		base.OnReloadStarted();
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( Clip1 <= _clipBeforeReload ) return;

		SetNextFire( CloseBeltTime );
		UpdateBelt();
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "SAW_RELOAD2", idleAfter: CloseBeltTime );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents ) return;
		UpdateBelt();
		// The v3 fire event can eject a loose belt link in place of the casing.
		var casingBody = Game.Random.Float( 0, 1 ) < 0.3f ? 3 : 2;
		EjectShells( 1, false, "models/shells.mdl", bodyGroup: casingBody );
	}

	void UpdateBelt()
	{
		ViewModel?.GetComponent<SkinnedModelRenderer>()?.SetBodyGroup( "rounds", Math.Clamp( 9 - Clip1, 0, 8 ) );
	}
}

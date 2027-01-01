using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "G43 semi-auto" ), Category( "Cry of Fear" )]
[WeaponPickup( "g43", "g43", 40, WeaponBucket.ShotgunOrPrecision, 1, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/g43", Mount = "cof" )]
public sealed class G43 : MagazineWeapon
{
	protected override bool HasRifleStock => true;

	string SightPrefix => Zoomed ? "iron-" : "";
	string EmptySuffix => Clip1 == 0 ? "_empty" : "";

	internal override float TacticalReloadTime => 2.73f;
	internal override float EmptyReloadTime => 3.16f;
	internal override float RecoilPerRound => 2.4f;
	internal override float AccuracyRecoveryDelay => 0.35f;
	internal override float DryFireDelay => 0.25f;
	internal override bool FitReloadAnimation => true;
	internal override string WorldModelPath => "police/models/weapons/g43/p_g43.mdl";
	internal override string ShotSound => "weapons_new/g43/g43_fire.wav";
	internal override string DeploySequence => $"draw{EmptySuffix}";
	internal override string RaiseSightsSequence => $"iron-to{EmptySuffix}";
	internal override string LowerSightsSequence => $"iron-from{EmptySuffix}";
	internal override string ShotSequence => Clip1 == 0 ? $"{SightPrefix}fire_last" : $"{SightPrefix}fire{Game.Random.Int( 1, 3 )}";
	internal override string EmptySequence => $"{SightPrefix}fire_empty";
	internal override string ReloadSequence => ReloadingFromEmpty ? "reload" : "reload_mid";
	internal override float? IdleAfterShot => PrimaryDelay;
	internal override (string Name, float? Delay) IdleAnimation => ($"{SightPrefix}idle{EmptySuffix}", null);
	protected override string ButtStrikeSequence => $"melee{EmptySuffix}";

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Rifle;
		Handedness = WeaponHandedness.Both;
		DeployTime = 33f / 30;
		PrimaryDelay = 0.9f;
		ClipMaxSize = 10;
		Ballistics = new() { Damage = 50, Range = 8192, Radius = 0 };
	}

	public override void PrimaryAttack()
	{
		if ( FireRound() ) SetNextFire( PrimaryDelay );
	}
}

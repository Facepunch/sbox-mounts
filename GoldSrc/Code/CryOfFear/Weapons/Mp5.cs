using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "MP5A3" ), Category( "Cry of Fear" )]
[WeaponPickup( "mp5", "mp5", 300, WeaponBucket.Primary, 1, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/mp5", Mount = "cof" )]
public sealed class Mp5 : AutomaticWeapon
{
	[Property, Hide] public int PickupRounds { get; set; } = 300;

	internal override int FreshPickupRounds => PickupRounds;
	internal override float TacticalReloadTime => 3;
	internal override float EmptyReloadTime => 3;
	internal override float RecoilPerRound => 0.35f;
	internal override float AccuracyRecoveryDelay => 0.35f;
	internal override float MeleeRecovery => 1.25f;
	internal override string EmptySequence => Zoomed ? null : "shoot_empty";
	internal override string DeploySequence => "deploy";
	internal override string ShotSequence => Zoomed ? "ironsights_shoot" : $"shoot{Game.Random.Int( 1, 3 )}";
	internal override string ReloadSequence => ReloadingFromEmpty ? "reload_empty" : "reload_regular";
	internal override string WorldModelPath => "police/models/weapons/tmp/p_tmp.mdl";
	internal override string RaiseSightsSequence => "to_ironsights";
	internal override string LowerSightsSequence => "from_ironsights";
	internal override (string Name, float? Delay) IdleAnimation => (Zoomed ? "ironsights_idle" : "idle", null);

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		PrimaryDelay = 0.06f;
		ClipMaxSize = 30;
		Ballistics = new() { Damage = 13, Range = 8192, Radius = 0 };
	}

	internal void ApplyMapAmmo( int rounds )
	{
		if ( rounds <= 0 ) return;
		PickupRounds = rounds;
		if ( rounds < ClipMaxSize ) Clip1 = rounds;
	}
}

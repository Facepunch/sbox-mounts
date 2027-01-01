using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "MP9" ), Category( "Cry of Fear" )]
[WeaponPickup( "tmp", "tmp", 300, WeaponBucket.Primary, 0, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/tmp", Mount = "cof" )]
public sealed class Tmp : AutomaticWeapon
{
	const float ShotInterval = 0.07f;
	internal override float TacticalReloadTime => 2.5f;
	internal override float EmptyReloadTime => 3.6f;
	internal override float FirstDrawTime => 44f / 30;
	internal override float RecoilPerRound => 0.25f;
	internal override float AccuracyRecoveryDelay => 0.25f;
	internal override string EmptySequence => null;
	internal override string DeploySequence => IsFirstDraw ? "draw_first" : "draw";
	internal override string ShotSequence => Zoomed ? "iron_shoot" : "shoot";
	internal override string ReloadSequence => ReloadingFromEmpty ? "reload_empty" : "reload";
	internal override string WorldModelPath => "police/models/weapons/tmp/p_tmp.mdl";
	internal override (string Name, float? Delay) IdleAnimation => (Zoomed ? "iron_idle" : "idle", null);

	internal override void Configure()
	{
		base.Configure();
		PrimaryDelay = ShotInterval;
		ClipMaxSize = 30;
		Ballistics = new() { Damage = 7, Range = 8192, Radius = 0 };
	}

}

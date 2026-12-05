using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Sledgehammer" ), Category( "Cry of Fear" )]
[WeaponPickup( "sledgehammer", null, 0, WeaponBucket.Melee, 4, SelectionBucket = 2, Weight = 1, ModelDirectory = "models/weapons/sledgehammer", Mount = "cof" )]
public sealed class Sledgehammer : MeleeWeapon
{
	internal override float StrikeDelay => 1;
	internal override Angles StrikePunch => default;
	// The swing sound is an event in the attack sequence.
	internal override string SwingSample => null;
	internal override string WorldModelPath => "police/models/weapons/sledgehammer/p_sledgehammer.mdl";

	internal override string ImpactSample( bool flesh ) =>
		flesh ? "weapons/sledgehammer/sledgehammer_hitbody.wav" : "weapons/sledgehammer/sledgehammer_hit.wav";

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Melee;
		Handedness = WeaponHandedness.Both;
		DeployTime = 49f / 30;
		PrimaryDelay = 2.66f;
		Ballistics = new() { Damage = 45, Range = 32, Radius = 0 };
	}

	public override void PrimaryAttack() => BeginSwing( "attack", Ballistics.Damage, PrimaryDelay );
	public override bool CanSecondaryAttack() => false;
}

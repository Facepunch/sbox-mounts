using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Axe" ), Category( "Cry of Fear" )]
[WeaponPickup( "axe", null, 0, Bucket = 2, Weight = 1, ModelDirectory = "models/weapons/axe",
		HudIcon = "gfx/vgui/weapons/axe/640_axe_slot.TGA", Mount = "cof" )]
public sealed class Axe : MeleeWeapon
{
	internal override float StrikeDelay => 0.26f;
	internal override Angles StrikePunch => default;
	internal override bool SwingSoundAtImpact => false;
	internal override float ImpactPitch => Game.Random.Int( 90, 110 ) / 100f;
	internal override string WorldModelPath => "models/weapons/axe/w_axe.mdl";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);

	internal override string ImpactSample( bool flesh ) =>
		flesh ? "weapons/axe/axe_hitbody.wav" : "weapons/axe/axe_hit.wav";

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Melee;
		DeployTime = 24f / 30;
		PrimaryDelay = 29f / 30;
		Ballistics = new() { Damage = 55, Range = 40, Radius = 0 };
	}

	public override void PrimaryAttack() => BeginSwing( "attack", Ballistics.Damage, PrimaryDelay );
	public override bool CanSecondaryAttack() => false;
}

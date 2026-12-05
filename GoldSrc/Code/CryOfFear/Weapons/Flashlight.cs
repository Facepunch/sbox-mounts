using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Flashlight" ), Category( "Cry of Fear" )]
[WeaponPickup( "flashlight", null, 0, WeaponBucket.Equipment, 1, SelectionBucket = 4, Weight = 1, ModelDirectory = "models/weapons/flashlight", Mount = "cof" )]
public sealed class Flashlight : PortableLight
{
	internal override string CookieName => "flashlight2";
	internal override string ToggleSequence => "switch";
	internal override string ToggleSound => "items/flashlight1.wav";
	internal override float? AutoLightDelay => 0.4f;
	internal override float StrikeDelay => 0.3f;
	internal override string WorldModelPath => "models/weapons/flashlight/p_flashlight.mdl";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", 1);

	public override void SecondaryAttack()
	{
		var sequence = TraceSwing( AimRay ).Hit ? "melee" : "melee_miss";
		BeginSwing( sequence, Ballistics.Damage, SecondaryDelay );
		SetNextFire( SecondaryDelay );
	}
}

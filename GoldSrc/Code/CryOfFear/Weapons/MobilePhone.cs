using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Mobile Phone" ), Category( "Cry of Fear" )]
[WeaponPickup( "mobile", null, 0, WeaponBucket.Equipment, 0, SelectionBucket = 1, Weight = 1, ModelDirectory = "models/weapons/mobile", Mount = "cof" )]
public sealed class MobilePhone : PortableLight
{
	internal override string CookieName => "flashlight";
	internal override string ToggleSequence => Lit ? "flashtosms" : "smstoflash";
	internal override float ToggleDelay => Lit ? 0.66f : 0.23f;
	internal override bool KeepLampMode => true;
	internal override float StrikeDelay => 0.133f;
	internal override bool SwingSoundAtImpact => false;
	internal override string WorldModelPath => "models/weapons/mobile/w_mobile.mdl";
	internal override string DeploySequence => Lit ? "draw_flash" : "draw_sms";
	internal override (string Name, float? Delay) IdleAnimation =>
		(Lit ? "idle_flash" : "idle_sms", null);

	internal override void Configure()
	{
		base.Configure();
		DeployTime = 14f / 30;
		PrimaryDelay = 1;
	}

	public override void SecondaryAttack()
	{
		BeginSwing( Lit ? "flash_punch" : "sms_punch", Ballistics.Damage, SecondaryDelay );
		SetNextFire( SecondaryDelay );
	}
}

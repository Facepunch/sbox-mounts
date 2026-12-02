namespace Source1.JabroniBrawl;

public sealed class BurstPistol : BulletWeapon
{
	internal const float BurstCycle = 0.4f;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		BurstMode = false;
		base.PrimaryAttack();
	}

	public override void SecondaryAttack()
	{
		Burst = new( 3, 0.04f, BurstCycle );
		BurstMode = true;
		base.PrimaryAttack();
	}
}

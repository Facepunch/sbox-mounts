namespace Source1.L4d2;

/// <summary>Carryable equipment whose retail primary action is not implemented yet.</summary>
public sealed class Equipment : Weapon
{
	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<L4d.SurvivorShove>().Swing();
}

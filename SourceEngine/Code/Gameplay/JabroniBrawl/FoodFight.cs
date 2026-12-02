namespace Source1.JabroniBrawl;

public sealed class FoodFight : MelonBlunderbuss
{
	protected override float PrimaryLaunchSpeed => 3200;
	protected override float ProjectileDamage => 8;
	protected override float LaunchSpread => 0.1f;

	public override bool HasSecondaryAmmo() => false;
	public override bool CanSecondaryAttack() => false;
}

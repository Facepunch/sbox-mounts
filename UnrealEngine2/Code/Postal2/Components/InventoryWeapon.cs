using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class InventoryWeapon : Weapon
{
	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
}

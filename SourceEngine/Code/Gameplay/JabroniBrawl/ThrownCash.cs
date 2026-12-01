namespace Source1.JabroniBrawl;

[Hide]
public sealed class ThrownCash : ThrownPickup
{
	internal const string PackModel = "models/jb/cash.mdl";
	const string CashAmmo = "mount://jbep3/scripts/ammo/cashpack.ammo";

	protected override float Lifetime => 60;
	protected override string PickupSound => "Weapon_Cash.Pickup";

	protected override bool Collect( PlayerController player )
	{
		var inventory = player.GetComponent<BaseInventoryComponent>();
		var ammo = GameResource.Load<BaseAmmoResource>( CashAmmo );
		return inventory.IsValid() && ammo is not null && inventory.GiveAmmo( ammo, 1 ) > 0;
	}
}

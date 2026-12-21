namespace Quake.Mods.Copper;

public sealed class AmmoBox : MapPickup
{
	[Property] public BaseAmmoResource Pool { get; set; }
	[Property] public int Amount { get; set; }
	[Property] public string Sound { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		base.OnCanPickup( inventory ) && inventory.GetAmmo( Pool ) < Pool.MaxReserve;

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		if ( !Ammo.Give( inventory, Pool, Amount ) ) return false;
		if ( Sound is not null ) MapAudio.Play( Sound, inventory.WorldPosition );
		return true;
	}
}

namespace Quake.Mods.Copper;

public sealed class KeyPickup : MapPickup
{
	[Property] public CampaignKeys Ledger { get; set; }
	[Property] public KeyRing.KeyColor Key { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory )
	{
		if ( !base.OnCanPickup( inventory ) || !Ledger.IsValid() ) return false;
		var count = Ledger.Balance( inventory.GetComponentInParent<PlayerController>() );
		return (Key == KeyRing.KeyColor.Gold ? count.Gold : count.Silver) < 15;
	}

	protected override bool GiveTo( BaseInventoryComponent inventory ) => Ledger.Give( inventory.GetComponentInParent<PlayerController>(), Key );

	protected override void Collected() => SetAvailable( false );
}

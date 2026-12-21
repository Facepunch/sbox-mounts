namespace Doom;

public sealed class TouchPickup : Component, Component.ITriggerListener
{
	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !other.IsValid() ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		switch ( GetComponent<BaseInventoryItem>() )
		{
			case Weapon weapon:
				inventory.PickupWorldItem( weapon );
				break;
			case { Inventory: null } supply when supply.CanPickup( inventory ):
				inventory.Add( supply );
				break;
		}
	}
}

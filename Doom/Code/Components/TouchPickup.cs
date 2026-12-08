namespace Doom;

public sealed class TouchPickup : Component, Component.ITriggerListener
{
	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !other.IsValid() ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		if ( GetComponent<BaseInventoryItem>() is { Inventory: null } item && item.CanPickup( inventory ) )
			inventory.Add( item );
	}
}

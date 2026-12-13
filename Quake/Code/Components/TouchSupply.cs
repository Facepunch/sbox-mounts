namespace Quake;

public sealed class TouchSupply : Component, Component.ITriggerListener
{
	internal static PlayerController LivingPlayer( BaseInventoryComponent inventory )
	{
		var player = inventory.GetComponentInParent<PlayerController>();
		return player.IsValid() && !DamageRules.IsDead( player ) ? player : null;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !other.IsValid() ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;
		if ( GetComponent<BaseInventoryItem>() is { Inventory: null } item && item.CanPickup( inventory ) )
			inventory.Add( item );
	}
}

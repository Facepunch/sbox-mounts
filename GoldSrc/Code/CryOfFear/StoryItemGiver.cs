using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class StoryItemGiver : MapEntity
{
	[Property] public string Key { get; set; }
	[Property] public string ItemName { get; set; }
	[Property] public Model ItemModel { get; set; }
	[Property] public string IconPath { get; set; }
	[Property] public string PickupSound { get; set; }
	[Property] public bool Droppable { get; set; }
	[Property] public bool DropIfFull { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !ItemModel.IsValid() ||
			activator?.GetComponentInParent<PlayerController>() is not { } player ||
			player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ||
			StoryItem.HasItem( inventory, Key ) ) return;

		var definition = new StoryItem.Definition( Key, ItemName, null, IconPath, PickupSound, Droppable );
		var item = StoryItem.Create( player.WorldTransform, definition, ItemModel );
		if ( Networking.IsActive ) item.GameObject.NetworkSpawn( false, inventory.Network.Owner );
		if ( inventory.Add( item ) ) return;
		if ( DropIfFull && item.IsValid() )
		{
			item.GameObject.Enabled = true;
			item.Network.DropOwnership();
		}
		else item.GameObject.Destroy();
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}

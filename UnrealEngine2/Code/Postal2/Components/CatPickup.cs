using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2;

public sealed class CatPickup : BaseInventoryItem
{
	[Sync( SyncFlags.FromHost )] public int Count { get; private set; } = 1;

	public override bool ShouldAvoid => true;
	protected override bool OnCanSwitchTo() => false;

	internal static bool Catch( BaseInventoryComponent inventory, GameObject prefab )
	{
		if ( inventory.Items.OfType<CatPickup>().FirstOrDefault() is not { } stack )
			return inventory.Pickup( prefab ) is CatPickup;
		stack.Count++;
		return true;
	}

	internal static bool TakeOne( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || inventory.Items.OfType<CatPickup>().FirstOrDefault() is not { Count: > 0 } stack ) return false;
		if ( --stack.Count == 0 ) stack.GameObject.Destroy();
		return true;
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Slot >= 0 && Inventory is not null ) return Inventory != inventory;
		var stack = inventory.Items.OfType<CatPickup>().FirstOrDefault( item => item != this );
		if ( stack is null ) return true;
		stack.Count += Count;
		GameObject.Destroy();
		return false;
	}
}

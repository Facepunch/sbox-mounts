namespace Doom;

public sealed class Backpack : BaseInventoryItem
{
	public readonly record struct Supply( BaseAmmoResource Pool, int Amount );
	[Property] public Supply[] Supplies { get; set; } = [];
	[Property] public SoundEvent PickupSound { get; set; }

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		inventory.GameObject.GetOrAddComponent<BackpackCapacity>();
		foreach ( var (pool, amount) in Supplies ) AmmoPickup.Give( inventory, pool, amount );

		if ( PickupSound is not null ) MapAudio.Play( PickupSound, WorldPosition, inventory.GetComponentInParent<PlayerController>() );
		GameObject.Destroy();
		return false;
	}
}

public sealed class BackpackCapacity : Component;

public sealed class AmmoPickup : BaseAmmoPickup
{
	[Property] public SoundEvent PickupSound { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		AmmoType is not null && inventory.GetAmmo( AmmoType ) < Capacity( inventory, AmmoType );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Give( inventory, AmmoType, Amount ) )
		{
			MapAudio.Play( PickupSound, WorldPosition, inventory.GetComponentInParent<PlayerController>() );
			GameObject.Destroy();
		}
		return false;
	}

	internal static bool Give( BaseInventoryComponent inventory, BaseAmmoResource pool, int amount )
	{
		if ( pool is null || amount <= 0 ) return false;
		int have = inventory.GetAmmo( pool );
		int add = System.Math.Min( amount, Capacity( inventory, pool ) - have );
		if ( add <= 0 ) return false;
		inventory.SetAmmo( pool, have + add );
		return true;
	}

	internal static int Capacity( BaseInventoryComponent inventory, BaseAmmoResource pool ) =>
		(int)System.Math.Min( int.MaxValue, (long)pool.MaxReserve * (inventory.GetComponent<BackpackCapacity>().IsValid() ? 2 : 1) );
}

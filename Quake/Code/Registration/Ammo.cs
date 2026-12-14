namespace Quake;

internal record Ammo( string Entity, string Title, string Box, int Small, int Capacity, string Icon )
{
	internal static readonly Ammo[] Types =
	[
		new( "item_shells", "Shells", "shell", 20, 100, "sb_shells" ),
		new( "item_spikes", "Nails", "nail", 25, 200, "sb_nails" ),
		new( "item_rockets", "Rockets", "rock", 5, 100, "sb_rocket" ),
		new( "item_cells", "Cells", "batt", 6, 100, "sb_cells" )
	];

	internal static readonly Ammo[] All = [.. Types, .. Mods.Rogue.Ammunition.Variants];

	internal static readonly Dictionary<string, Ammo> ByClass = All.ToDictionary( ammo => ammo.Entity, System.StringComparer.Ordinal );

	internal string Pool => $"ammo/{Box}.ammo";
	internal string Model( bool large ) => $"maps/b_{Box}{(large ? 1 : 0)}.bsp";
	internal string Prefab( bool large ) => $"items/{Box}{(large ? 1 : 0)}.prefab";

	internal static int Limit( BaseInventoryComponent inventory, BaseAmmoResource pool ) =>
		inventory.GetComponent<IAmmoCapacity>()?.Limit( pool ) ?? pool.MaxReserve;

	internal static bool Give( BaseInventoryComponent inventory, BaseAmmoResource pool, int amount )
	{
		if ( pool is null || amount <= 0 ) return false;
		if ( inventory.GetComponent<IAmmoCapacity>() is not { } capacity )
			return inventory.GiveAmmo( pool, amount ) > 0;

		int have = inventory.GetAmmo( pool );
		int grant = System.Math.Min( amount, capacity.Limit( pool ) - have );
		if ( grant <= 0 ) return false;
		inventory.SetAmmo( pool, have + grant );
		return true;
	}

	internal virtual AmmoPickup AddPickup( GameObject go, GameMount mount, string game ) => go.AddComponent<AmmoPickup>();

	internal AmmoPrefab CreatePickup( string game, bool large )
	{
		var model = Model( large );
		int amount = Small * (large ? 2 : 1);
		return new AmmoPrefab( this, game, model, amount, $"{Title} ({amount})" );
	}
}

internal sealed class AmmoPool( Ammo ammo, string game ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource
	{
		Title = ammo.Title,
		MaxReserve = ammo.Capacity,
		Icon = Host.HudPicture( game, ammo.Icon )
	};
}

internal interface IAmmoCapacity
{
	int Limit( BaseAmmoResource pool );
}

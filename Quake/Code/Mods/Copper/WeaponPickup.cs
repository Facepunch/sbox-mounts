namespace Quake.Mods.Copper;

public sealed class WeaponPickup : MapPickup
{
	[Property] public string Prefab { get; set; }
	[Property] public BaseAmmoResource Pool { get; set; }
	[Property] public int Amount { get; set; }
	[Property] public bool Deathmatch { get; set; }
	[Property] public string Sound { get; set; }

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		if ( !GiveWeapon( inventory, true ) ) return false;
		if ( Cooperative || (!Deathmatch && CampaignLoadout.IsMultiplayer) )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( player.GetComponentInChildren<BaseInventoryComponent>() is { } ally && ally != inventory )
					GiveWeapon( ally, false );
		}
		return true;
	}

	private bool GiveWeapon( BaseInventoryComponent inventory, bool collector )
	{
		var owned = inventory.Items.OfType<Weapon>().FirstOrDefault( item =>
			string.Equals( item.GameObject.PrefabInstanceSource, Prefab, System.StringComparison.OrdinalIgnoreCase ) );
		int reserve = inventory.GetAmmo( Pool );
		var weapon = owned ?? inventory.Pickup( Prefab ) as Weapon;
		if ( !weapon.IsValid() ) return false;
		// The prefab may seed an empty reserve. Copper grants the map pickup's amount exactly once.
		inventory.SetAmmo( Pool, (int)System.Math.Min( (long)reserve + Amount, Pool.MaxReserve ) );
		if ( collector && !owned.IsValid() && ShouldSelect( inventory, weapon ) ) inventory.Switch( weapon );
		if ( Sound is not null ) MapAudio.Play( Sound, inventory.WorldPosition );
		return true;
	}

	private bool ShouldSelect( BaseInventoryComponent inventory, Weapon weapon )
	{
		if ( Deathmatch ) return Weapon.StockRank( weapon ) > Weapon.StockRank( inventory.ActiveItem );
		var player = inventory.GetComponentInParent<PlayerController>();
		return weapon switch
		{
			Launcher => player.GetComponent<QuadDamage>()?.Effective != true && player.GetComponent<RingOfShadows>()?.Effective != true,
			Thunderbolt => !LiquidMap.IsWaistDeep( player ),
			_ => true
		};
	}
}

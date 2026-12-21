namespace Quake;

[Hide]
public sealed class StockArsenal : Component
{
	internal CampaignLoadout Loadout { get; set; }

	// The sandbox player holsters before broadcasting the confirmed death.
	private Weapon dyingWeapon;
	private float dyingTime;
	internal Weapon DyingWeapon => dyingTime == Time.Now ? dyingWeapon : null;

	internal void RememberDyingWeapon( Weapon weapon )
	{
		dyingWeapon = weapon;
		dyingTime = Time.Now;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost && Network.Active ) Network.Refresh( this );
	}

	internal static Weapon BestWeapon( BaseInventoryComponent inventory )
	{
		Weapon best = null;
		int bestRank = 0;
		foreach ( var item in inventory.Items )
		{
			if ( item is not Weapon weapon ) continue;
			int rank = weapon switch
			{
				Thunderbolt when inventory.HasAmmo( weapon.PrimaryAmmoType ) && CanUseLightning( inventory ) => 6,
				Nailgun { Super: true, Lava: false } when inventory.HasAmmo( weapon.PrimaryAmmoType, 2 ) => 5,
				Shotgun { DoubleBarreled: true } when inventory.HasAmmo( weapon.PrimaryAmmoType, 2 ) => 4,
				Nailgun { Super: false, Lava: false } when inventory.HasAmmo( weapon.PrimaryAmmoType ) => 3,
				Shotgun { DoubleBarreled: false } when inventory.HasAmmo( weapon.PrimaryAmmoType ) => 2,
				Axe => 1,
				_ => 0
			};
			if ( rank <= bestRank ) continue;
			best = weapon;
			bestRank = rank;
		}
		return best;
	}

	private static bool CanUseLightning( BaseInventoryComponent inventory ) =>
		inventory.GetComponentInParent<PlayerController>() is not { } player || !LiquidMap.IsWaistDeep( player );
}

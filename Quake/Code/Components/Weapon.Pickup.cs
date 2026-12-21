namespace Quake;

public abstract partial class Weapon
{
	public enum StockRules { None, Campaign, Cooperative, Deathmatch }

	[Property] public StockRules StockPickup { get; set; }
	[Property] public string PickupSound { get; set; }
	[Property] public string PickupMessage { get; set; }
	[Property] public bool CampaignPickup { get; set; }
	[Property] public bool StaysInCoop { get; set; }
	[Property] public Doo OnPickup { get; set; }

	private Weapon OwnedWeapon( BaseInventoryComponent inventory ) => inventory.Items.OfType<Weapon>().FirstOrDefault( item =>
		item != this && !item.GameObject.IsDestroyed && item.Inventory == inventory && item.GetType() == GetType()
		&& item.GameObject.PrefabInstanceSource == GameObject.PrefabInstanceSource );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( StockPickup == StockRules.Cooperative || (StaysInCoop && CampaignLoadout.IsMultiplayer) )
		{
			if ( OwnedWeapon( inventory ).IsValid() ) return false;
			bool hadAmmo = PrimaryAmmoType is { } poolBefore && inventory.HasAmmo( poolBefore );
			if ( inventory.Pickup( GameObject.PrefabInstanceSource ) is Weapon copy )
			{
				if ( hadAmmo ) Ammo.Give( inventory, PrimaryAmmoType, StartingAmmo );
				PlayPickup( inventory );
				inventory.Switch( copy );
			}
			return false;
		}

		if ( StockPickup != StockRules.None && OwnedWeapon( inventory ) is { } owned )
		{
			if ( PrimaryAmmoType is { } ammo ) Ammo.Give( inventory, ammo, StartingAmmo );
			SelectStockWeapon( inventory, owned );
			Collected( inventory );
			GameObject.Destroy();
			return false;
		}

		if ( UsesAmmo && PrimaryAmmoType is { } pool && Ammo.Limit( inventory, pool ) != pool.MaxReserve
			&& OwnedWeapon( inventory ).IsValid() )
		{
			if ( Ammo.Give( inventory, pool, StartingAmmo ) )
			{
				Collected( inventory );
				GameObject.Destroy();
			}
			return false;
		}

		var added = base.OnAdding( inventory );
		if ( GameObject.IsDestroyed ) Collected( inventory );
		return added;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		if ( CampaignPickup && PrimaryAmmoType is { } ammo && inventory.HasAmmo( ammo ) )
			Ammo.Give( inventory, ammo, StartingAmmo );

		if ( PickupRenderer.IsValid() && PickupRenderer.GetComponent<SpinningOrb>( true ) is { } spin )
		{
			spin.Destroy();
			PickupRenderer.LocalRotation = Rotation.Identity;
		}
		CampaignPickup = false;
		StaysInCoop = false;
		base.OnAdded( inventory );
		inventory.GetComponent<Mods.Rogue.AlternateLoadout>()?.Unlock( inventory, this );
		if ( StockPickup != StockRules.None )
		{
			SelectStockWeapon( inventory, this );
			StockPickup = StockRules.None;
			GetComponent<TouchSupply>( true )?.Destroy();
		}
		Collected( inventory );
	}

	private void SelectStockWeapon( BaseInventoryComponent inventory, Weapon weapon )
	{
		if ( StockPickup != StockRules.Deathmatch || StockRank( weapon ) > StockRank( inventory.ActiveItem ) )
			inventory.Switch( weapon );
	}

	internal static int StockRank( BaseInventoryItem item ) => item switch
	{
		Thunderbolt => 6,
		Launcher { Grenade: false } => 5,
		Nailgun { Super: true } => 4,
		Launcher => 3,
		Shotgun { DoubleBarreled: true } => 2,
		Nailgun => 1,
		_ => 0
	};

	private void PlayPickup( BaseInventoryComponent inventory )
	{
		if ( PickupSound is { } sound ) MapAudio.Play( sound, inventory.WorldPosition );
		if ( PickupMessage is not null && inventory.GetComponentInParent<PlayerController>() is { } player )
			PickupFeedback.Show( player, PickupMessage );
	}

	private void Collected( BaseInventoryComponent inventory )
	{
		GetComponent<SupplyOrigin>( true )?.Collected( inventory );
		PlayPickup( inventory );
		PickupSound = null;
		PickupMessage = null;
		var action = OnPickup;
		OnPickup = null;
		inventory.RunDoo( action, c => c.SetArgument( "user", inventory.GameObject ) );
	}
}

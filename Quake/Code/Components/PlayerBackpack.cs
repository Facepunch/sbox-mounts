namespace Quake;

public sealed class PlayerBackpack : BaseInventoryItem
{
	[Property] public BaseAmmoResource[] Pools { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public string WeaponPath { get; set; }
	[Property] public int[] Amounts { get; set; }
	[Property] public bool RankedSelection { get; set; }
	[Property] public bool Rerelease { get; set; }

	internal static void Drop( CampaignLoadout loadout, BaseInventoryComponent inventory, Weapon active, Vector3 feet )
	{
		if ( loadout.Mode == MatchMode.Campaign && !CampaignLoadout.IsMultiplayer ) return;
		if ( loadout.Backpack is null || PrefabFile.Load( loadout.Backpack ) is not { } prefab ) return;
		var go = GameObject.Clone( prefab, new Transform( feet ), startEnabled: false );
		var pack = go.GetComponent<PlayerBackpack>( true );
		pack.Amounts = pack.Pools.Select( inventory.GetAmmo ).ToArray();
		if ( pack.Amounts.All( amount => amount <= 0 ) )
		{
			go.Destroy();
			return;
		}

		if ( active.IsValid() && !string.IsNullOrEmpty( active.GameObject.PrefabInstanceSource ) && loadout.Weapons.Take( 8 ).Contains( active.GameObject.PrefabInstanceSource, System.StringComparer.OrdinalIgnoreCase ) )
		{
			pack.WeaponPath = active.GameObject.PrefabInstanceSource;
			if ( loadout.Rerelease && active.PrimaryAmmoType is { } pool )
			{
				int index = System.Array.IndexOf( pack.Pools, pool );
				if ( index >= 0 )
				{
					int minimum = active switch { Shotgun or Launcher => 5, Nailgun => 20, Thunderbolt => 15, _ => 0 };
					pack.Amounts[index] = System.Math.Max( pack.Amounts[index], minimum );
				}
			}
		}
		pack.Rerelease = loadout.Rerelease;
		pack.RankedSelection = loadout.Mode.IsDeathmatch() || loadout.Rerelease;
		go.Enabled = true;
		Toss( go );
	}

	internal static void Toss( GameObject pack )
	{
		pack.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 120;
		if ( pack.GetComponent<Rigidbody>() is { } body )
			body.Velocity = new Vector3( Game.Random.Float( -100, 100 ), Game.Random.Float( -100, 100 ), 300 );
		if ( Networking.IsActive ) pack.NetworkSpawn();
	}

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		!GameObject.IsDestroyed && inventory.GetComponentInParent<PlayerController>() is { } player && CampaignLoadout.Vitals( player ) is { Health: > 0 };

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || !OnCanPickup( inventory ) || Amounts is null ) return false;
		var reserves = Pools.Select( inventory.GetAmmo ).ToArray();
		Weapon weapon = null;
		if ( WeaponPath is not null )
			weapon = inventory.Items.OfType<Weapon>().FirstOrDefault( item =>
				string.Equals( item.GameObject.PrefabInstanceSource, WeaponPath, System.StringComparison.OrdinalIgnoreCase ) )
				?? inventory.Pickup( WeaponPath ) as Weapon;

		// A newly acquired gun seeds its own ammo. Only the pack's contents should count.
		for ( int i = 0; i < Pools.Length; i++ )
			inventory.SetAmmo( Pools[i], (int)System.Math.Min( (long)reserves[i] + Amounts[i], Pools[i].MaxReserve ) );

		if ( weapon.IsValid() && (!RankedSelection || Weapon.StockRank( weapon ) > Weapon.StockRank( inventory.ActiveItem )) )
		{
			var player = inventory.GetComponentInParent<PlayerController>();
			if ( !Rerelease || weapon is not Thunderbolt || !LiquidMap.IsWaistDeep( player ) )
				inventory.Switch( weapon );
		}
		if ( Sound is not null ) MapAudio.Play( Sound, inventory.WorldPosition );
		GameObject.Destroy();
		return false;
	}
}

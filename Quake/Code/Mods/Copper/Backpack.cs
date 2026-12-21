namespace Quake.Mods.Copper;

public sealed class Backpack : MapPickup
{
	[Property] public bool Big { get; set; }
	[Property] public BaseAmmoResource[] Pools { get; set; }
	[Property] public string AmmoSound { get; set; }
	[Property] public string ArmorSound { get; set; }
	private int shells, nails, rockets, cells, points;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		int scale = Big ? 2 : 1;
		shells = scale * Game.Random.Int( 6, 8 );
		nails = scale * Game.Random.Int( 12, 16 );
		rockets = Big ? 2 : 0;
		cells = Big ? 3 : 0;
	}

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		if ( Pools is not { Length: 4 } || Pools.Any( pool => pool is null ) ) return false;
		var player = inventory.GetComponentInParent<PlayerController>();
		bool gaveAmmo = false;
		int excessShells = Give( 0, shells );
		int excessNails = Give( 1, nails );
		int excessRockets = Give( 2, rockets );
		int excessCells = Give( 3, cells );
		shells -= excessShells;
		nails -= excessNails;
		rockets -= excessRockets;
		cells -= excessCells;
		points = (points + excessShells + (excessNails + 1) / 2 + 3 * (excessRockets + excessCells)) / 2;
		if ( points > 0 )
		{
			var armor = player.GetOrAddComponent<Armor>();
			armor.Equip( armor.Points > 0 ? armor.Grade : Armor.Tier.Green, armor.Points + points, 500 );
		}
		if ( (gaveAmmo ? AmmoSound : ArmorSound) is { } sound ) MapAudio.Play( sound, player.WorldPosition );
		return true;

		int Give( int index, int amount )
		{
			var pool = Pools[index];
			int have = inventory.GetAmmo( pool );
			int grant = System.Math.Clamp( pool.MaxReserve - have, 0, amount );
			if ( grant > 0 )
			{
				inventory.SetAmmo( pool, have + grant );
				gaveAmmo = true;
			}
			return amount - grant;
		}
	}
}

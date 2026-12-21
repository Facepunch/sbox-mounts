namespace Quake;

internal sealed class AmmoPrefab( Ammo ammo, string game, string model, int amount, string title, bool backpack = false )
	: BoxPickupPrefab( game, model, title, backpack ? Vector3.Up * 28 : null )
{
	protected override bool Configure( GameObject go, string directory )
	{
		var pool = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/{ammo.Pool}" );
		if ( pool is null ) return false;
		var pickup = ammo.AddPickup( go, Host, game );
		pickup.DisplayName = go.Name;
		pickup.AmmoType = pool;
		pickup.Amount = amount;
		pickup.ConsumeWhenFull = backpack;
		if ( !backpack && System.Array.IndexOf( Ammo.Types, ammo ) >= 0 )
		{
			pickup.PickupMessage = $"You got the {ammo.Title.ToLowerInvariant()}";
			pickup.SelectStockWeapon = directory.Equals( "id1", System.StringComparison.OrdinalIgnoreCase )
				|| directory.Equals( "rerelease/id1", System.StringComparison.OrdinalIgnoreCase );
		}
		pickup.PickupSound = Host.AssetPath( game, "sound/weapons/lock4.wav", "vsnd" );
		return true;
	}
}

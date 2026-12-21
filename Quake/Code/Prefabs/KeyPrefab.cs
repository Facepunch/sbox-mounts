namespace Quake;

internal sealed record KeyStyle( string Prefix, string Sound, string Title, string ItemName )
{
	internal static readonly KeyStyle[] Types = [new( "w", "medkey", "Medieval", "key" ), new( "m", "runekey", "Runic", "runekey" ), new( "b", "basekey", "Base", "keycard" )];
	internal static KeyStyle FromWorld( int worldType ) => worldType is 1 or 2 ? Types[worldType] : Types[0];
	internal string Model( bool silver ) => $"progs/{Prefix}_{(silver ? 's' : 'g')}_key.mdl";
	internal string Item( bool silver ) => $"items/{Prefix}_{(silver ? 's' : 'g')}_key.prefab";

	internal MapKey AddPickup( GameObject go, GameMount mount, string game, bool silver, bool stockPlacement, MatchMode mode )
	{
		BoxPickupPrefab.AddTrigger( go, Vector3.Up * (stockPlacement ? 4 : 28) );
		var key = go.AddComponent<MapKey>();
		key.Color = silver ? KeyRing.KeyColor.Silver : KeyRing.KeyColor.Gold;
		key.PickupMessage = $"You got the {(silver ? "silver" : "gold")} {ItemName}";
		key.PickupSound = mount.SoundEvent( game, $"sound/misc/{Sound}.wav" );
		key.StockPlacement = stockPlacement;
		key.Mode = mode;
		return key;
	}
}

internal sealed class KeyPrefab( string game, KeyStyle style, bool silver )
	: BoxPrefab( game, style.Model( silver ), $"{style.Title} {(silver ? "silver" : "gold")} key", pickup: true )
{
	protected override bool ConfigureBox( GameObject go, string directory )
	{
		go.AddComponent<Rigidbody>();
		style.AddPickup( go, Host, directory, silver, false, MatchMode.Campaign );
		return true;
	}
}

namespace Quake;

partial class MapBuilder
{
	private void RegisterSupply( string name, BaseInventoryItem item )
	{
		if ( !deathmatch )
		{
			RegisterRemoval( name, item );
			return;
		}

		var spot = new GameObject( true, name ?? item.GameObject.Name ) { WorldTransform = item.WorldTransform };
		var spawn = spot.AddComponent<SupplyRespawn>();
		spawn.Template = item.GameObject;
		spawn.Delay = item switch
		{
			HealthPickup or ArmorPickup => 20,
			PowerupPickup { Kind: Artifact.Ring or Artifact.Pentagram } => 300,
			PowerupPickup => 60,
			_ => 30
		};
		spawn.Sound = Host.AssetPath( PakDir, "sound/items/itembk2.wav", "vsnd" );
		item.GameObject.SetParent( spot, true );
		item.GameObject.Enabled = false;
		RegisterRemoval( name, spawn );
	}
}

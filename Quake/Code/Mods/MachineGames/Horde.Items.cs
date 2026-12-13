namespace Quake.Mods.MachineGames;

public sealed partial class Horde
{
	[Property] public Vector3[] ItemStarts { get; set; }
	[Property] public string HealthBoxPath { get; set; }
	[Property] public string ArmorPath { get; set; }
	[Property] public Color32[] SpawnColors { get; set; }
	private GameObject[] rewards;

	private void RestockItems()
	{
		if ( ItemStarts is not { Length: > 0 } ) return;
		rewards ??= new GameObject[ItemStarts.Length];
		for ( int i = 0; i < rewards.Length; i++ )
			if ( !rewards[i].IsValid() ) _ = SpawnItem( i );
	}

	private async Task SpawnItem( int index )
	{
		await GameTask.DelaySeconds( Game.Random.Float( 0, 2 ) );
		if ( !IsValid || rewards[index].IsValid() ) return;
		bool health = Game.Random.Float( 0, 6 ) < 5;
		var path = health ? HealthBoxPath : ArmorPath;
		if ( path is null || PrefabFile.Load( path ) is not { } prefab ) return;
		var origin = ItemStarts[index] + (health ? new Vector3( -16, -16, 1 ) : Vector3.Up);
		var item = GameObject.Clone( prefab, new Transform( origin ) );
		if ( !item.IsValid() ) return;
		rewards[index] = item;
		if ( Networking.IsActive ) item.NetworkSpawn();
		ShowSpawn( origin + Vector3.Up * 7 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSpawn( Vector3 position )
	{
		if ( !Application.IsHeadless && SpawnColors is { Length: > 0 } ) Splash.Teleport( position, SpawnColors );
	}
}

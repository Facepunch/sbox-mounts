namespace Quake.Mods.MachineGames;

[Hide]
public sealed class HordeAmmo : Component
{
	[Property] public string[] Boxes { get; set; }
	[Property] public Doo OnCollected { get; set; }
	[Property] public Color32[] Colors { get; set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost ) _ = SpawnAfter( Game.Random.Float( 10, 13 ) );
	}

	public void Refill()
	{
		if ( Networking.IsHost ) _ = SpawnAfter( 20 );
	}

	private async Task SpawnAfter( float seconds )
	{
		await GameTask.DelaySeconds( seconds );
		if ( !IsValid || Boxes is not { Length: 8 } ) return;
		bool large = Game.Random.Float() < 0.25f;
		int kind = Game.Random.Int( 0, 19 ) switch { < 7 => 0, < 14 => 1, < 17 => 2, _ => 3 };
		if ( Boxes[kind * 2 + (large ? 1 : 0)] is not { } path || PrefabFile.Load( path ) is not { } prefab ) return;
		int offset = large ? 16 : 12;
		var origin = WorldPosition - new Vector3( offset, offset, -1 );
		var box = GameObject.Clone( prefab, new Transform( origin ) );
		if ( box.GetComponent<AmmoPickup>() is { } pickup )
		{
			pickup.ShareWithPlayers = true;
			pickup.OnPickup = OnCollected;
		}
		if ( Networking.IsActive ) box.NetworkSpawn();
		ShowSplash( origin + Vector3.Up * 7 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSplash( Vector3 position )
	{
		if ( !Application.IsHeadless && Colors is { Length: > 0 } ) Splash.Teleport( position, Colors );
	}
}

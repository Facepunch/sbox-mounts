namespace BlackOps2;

/// <summary>Swaps the map for the flat one without going through the menu.</summary>
static class TestMapCommand
{
	const string FullPath = $"mount://{GameMount.Id}/{TestMap.MapPath}.scene";
	const float LongestWait = 15;

	[ConCmd( "bo2.flat_map", ConVarFlags.Server, Help = "Go to the flat Black Ops II test map." )]
	public static async void Go()
	{
		if ( Game.ActiveScene is not { } scene || !Networking.IsHost || scene.GetAllComponents<MapInstance>().FirstOrDefault( x => x.UseMapFromLaunch ) is not { } map ) return;
		if ( map.MapName == FullPath ) return;
		map.UnloadMap();
		map.MapName = FullPath;
		map.Enabled = false;
		map.Enabled = true;
		for ( TimeSince waited = 0; waited < LongestWait && map.IsValid() && !map.IsLoaded; ) await GameTask.DelayRealtime( 50 );
		if ( !map.IsValid() ) return;
		// Everyone would fall forever otherwise
		var spawns = scene.GetAllComponents<SpawnPoint>().Where( x => x.GameObject.Name == TestMap.SpawnName ).ToArray();
		if ( spawns.Length == 0 ) return;
		int next = 0;
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
		{
			player.WorldPosition = spawns[next++ % spawns.Length].WorldPosition;
			if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
			player.Transform.ClearInterpolation();
		}
	}
}

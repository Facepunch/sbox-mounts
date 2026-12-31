using System;

namespace Source1;

[Hide]
public sealed class MapSpawn : Component, IMapOutputs
{
	[Property] public Doo OnNewGame { get; set; }
	[Property] public Doo OnMapSpawn { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnNewGame = output( "OnNewGame", false );
		OnMapSpawn = output( "OnMapSpawn", false );
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		// Mounted levels start fresh, including after ChangeLevel reloads the game.
		if ( OnNewGame is not null ) RunDoo( OnNewGame );
		if ( OnMapSpawn is not null ) RunDoo( OnMapSpawn );
	}
}

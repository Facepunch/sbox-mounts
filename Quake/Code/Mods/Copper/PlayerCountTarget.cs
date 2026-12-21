namespace Quake.Mods.Copper;

[Hide]
public sealed class PlayerCountTarget : Component
{
	[Property] public Component Map { get; set; }
	[Property] public Doo[] Outputs { get; set; }
	[Property] public Doo RemoveTargets { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public bool Multiplayer { get; set; }
	[Property] public bool Cumulative { get; set; }
	[Property] public int PlayersPerTarget { get; set; } = 1;

	public void Activate( GameObject user )
	{
		if ( Networking.IsHost ) _ = Fire( user );
	}

	private async Task Fire( GameObject user )
	{
		var map = Map;
		var outputs = Outputs;
		var removals = RemoveTargets;
		bool cumulative = Cumulative, multiplayer = Multiplayer;
		int groupSize = PlayersPerTarget;
		if ( Delay > 0 ) await GameTask.DelaySeconds( Delay );
		if ( !map.IsValid() ) return;
		int clients = multiplayer ? System.Math.Max( 1, Connection.All.Count ) : 1;
		int group = (clients - 1) / groupSize;
		for ( int i = cumulative ? 0 : group; i <= group && i < outputs.Length; i++ )
			if ( outputs[i] is { } output ) map.RunDoo( output, c => c.SetArgument( "user", user.IsValid() ? user : null ) );
		if ( removals is not null ) map.RunDoo( removals );
	}
}

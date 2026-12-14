namespace Quake;

[Hide]
public sealed class FlagGoal : Component, Component.ITriggerListener
{
	[Property] public FlagMatch Match { get; set; }
	[Property] public FlagMatch.Team Team { get; set; }
	[Property] public string Sound { get; set; }

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 6, WorldPosition + Vector3.Down * 256 ).WithTag( "world" ).Run();
		if ( floor.Hit ) WorldPosition = floor.EndPosition;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || !Match.IsValid() ) return;
		if ( other.GetComponentInParent<PlayerController>() is not { } player || player.Network.Owner is not { } owner
			|| CampaignLoadout.Vitals( player ) is not { Health: > 0 } ) return;
		var team = Match.TeamFor( owner );
		if ( team != Team ) Match.Capture( team, FlagMatch.Team.Neutral, player, Sound, WorldPosition );
	}
}

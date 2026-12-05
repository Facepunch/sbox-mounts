namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Team Score" ), Category( "Day of Defeat" )]
public sealed class TeamScore : Component
{
	[Sync( SyncFlags.FromHost )] public int Allies { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Axis { get; private set; }

	internal void Award( ObjectiveTeam team, int points )
	{
		if ( !Networking.IsHost ) return;
		if ( team is ObjectiveTeam.Neutral or ObjectiveTeam.Allies ) Allies += points;
		if ( team is ObjectiveTeam.Neutral or ObjectiveTeam.Axis ) Axis += points;
	}
}

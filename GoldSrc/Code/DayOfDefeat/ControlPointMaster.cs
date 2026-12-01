using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Control Point Master" ), Category( "Day of Defeat" )]
public sealed class ControlPointMaster : MapEntity
{
	[Property] public string Group { get; set; }
	[Property] public Doo OnAlliesCapture { get; set; }
	[Property] public Doo OnAxisCapture { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int AlliesScore { get; private set; }
	[Property, Sync( SyncFlags.FromHost )] public int AxisScore { get; private set; }
	[Sync( SyncFlags.FromHost )] int WinnerValue { get; set; }
	[Property]
	public ObjectiveTeam Winner
	{
		get => (ObjectiveTeam)WinnerValue;
		private set => WinnerValue = (int)value;
	}

	internal void Captured( ObjectiveTeam team, int score, GameObject activator )
	{
		if ( !CanTrigger || !RoundState.IsPlaying( Map ) || team == ObjectiveTeam.Neutral || Winner != ObjectiveTeam.Neutral ) return;
		if ( team == ObjectiveTeam.Allies ) AlliesScore += score;
		else AxisScore += score;

		var points = Map.Entities.OfType<ControlPoint>().Where( point => point.IsValid() && point.Group == Group ).ToArray();
		if ( points.Length == 0 || points.Any( point => point.Owner != team ) ) return;
		Winner = team;
		Fire( Winner == ObjectiveTeam.Allies ? OnAlliesCapture : OnAxisCapture, activator );
	}

	internal void ResetRound() => Winner = ObjectiveTeam.Neutral;
}

using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Score Event" ), Category( "Day of Defeat" )]
public sealed class ScoreEvent : MapEntity
{
	/// <summary>A neutral team value awards the points to both teams.</summary>
	[Property] public TeamScore Score { get; set; }
	[Property] public ObjectiveTeam Team { get; set; }
	[Property] public int Points { get; set; }
	[Property] public string ResetGroup { get; set; }
	[Property] public int ItemResetDelay { get; set; }
	[Property] public int RoundResetDelay { get; set; }
	[Property] public TitleMessage Message { get; set; }

	TimeUntil _resetAt;
	bool _resetPending;

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		if ( RoundResetDelay > 0 && !Map.GameObject.GetOrAddComponent<RoundState>().EndRound( RoundResetDelay ) ) return;

		if ( !string.IsNullOrEmpty( Message.Text ) ) ShowMessage();
		(Score ?? Map.GetComponent<TeamScore>())?.Award( Team, Points );
		if ( ItemResetDelay == 0 ) return;

		_resetAt = ItemResetDelay;
		_resetPending = true;
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	internal void ResetRound() => _resetPending = false;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowMessage() => Scene.GetSystem<MessageDisplay>()?.Show( Message );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !CanTrigger || !_resetPending || _resetAt > 0 ) return;

		_resetPending = false;
		foreach ( var item in Map.Entities.OfType<ObjectiveItem>() )
		{
			if ( item.IsValid() && (string.IsNullOrEmpty( ResetGroup ) || item.Group == ResetGroup) )
				item.ResetForScoreEvent();
		}
	}
}

using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class GameScore : MapEntity
{
	[Property] public int Points { get; set; }
	[Property] public bool AllowNegative { get; set; }
	[Property] public bool AwardToTeam { get; set; }

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void Trigger( GameObject activator = null )
	{
		// Free-for-all has no teammates to receive a team award.
		if ( !Networking.IsHost || !CanTrigger || AwardToTeam || !Map.IsValid() || !activator.IsValid() ||
			!activator.GetComponent<PlayerController>().IsValid() || !IsMasterTriggered( activator ) ) return;

		var scores = Map.GameObject.GetOrAddComponent<MapScores>().Points;
		var owner = activator.Network.Owner;
		var key = owner?.Id ?? activator.Id;
		scores.TryGetValue( key, out var previous );
		var delta = Points;
		if ( delta < 0 && !AllowNegative ) delta = previous <= 0 ? 0 : System.Math.Max( delta, -previous );
		if ( delta == 0 ) return;
		var total = scores[key] = previous + delta;
		if ( owner is null && Application.IsDedicatedServer ) return;
		using ( Rpc.FilterInclude( owner ?? Connection.Local ) ) ShowScore( total );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowScore( int points )
	{
		if ( Application.IsDedicatedServer ) return;
		Scene.GetSystem<MessageDisplay>().Show( new TitleMessage
		{
			Text = $"Map score: {points}", Color = Color.White, Position = new Vector2( -0.03f, 0.15f ),
			HoldTime = 2, FadeOut = 0.3f
		} );
	}
}

[Hide]
public sealed class MapScores : Component
{
	[Property] public Dictionary<System.Guid, int> Points { get; set; } = [];
}

namespace Doom;

public sealed class BossFloor : Component
{
	public sealed record Rule( int Actor, int Tag, SectorAction Action, int Amount = 0 );
	[Property] public Rule[] Rules { get; set; } = [];
	[Property] public string DestinationMap { get; set; }
	private readonly HashSet<int> activated = [];

	internal async void BossDied( int deathTics, int actor )
	{
		if ( !Networking.IsHost || activated.Contains( actor ) ) return;
		await Task.DelaySeconds( deathTics / 35f );
		if ( !IsValid || activated.Contains( actor ) ) return;
		if ( GetComponentsInChildren<FloorBoss>().Any( b => b.BossFloor == this && b.ActorId == actor && b.Health > 0 ) ) return;
		if ( !Scene.GetAllComponents<PlayerController>().Any( p => p.GetComponents<IDamageable>().Any( h => h.Health > 0 ) ) ) return;

		activated.Add( actor );
		foreach ( var rule in Rules )
		{
			if ( rule.Actor != actor ) continue;
			if ( rule.Action == SectorAction.Exit )
			{
				EpisodeEnding.Exit( this, DestinationMap );
				return;
			}
			foreach ( var sector in GetComponentsInChildren<MovableSector>() )
				if ( sector.Tag == rule.Tag ) sector.Start( rule.Action, rule.Amount );
		}
	}
}

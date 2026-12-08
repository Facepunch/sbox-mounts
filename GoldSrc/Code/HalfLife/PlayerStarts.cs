namespace GoldSrc.HalfLife;

[Hide]
public sealed class PlayerStarts : Component, Component.INetworkListener
{
	[Property] public SpawnPoint Campaign { get; set; }
	[Property] public List<SpawnPoint> Multiplayer { get; set; } = [];

	protected override void OnEnabled() => Select( Maps.MapState.SoloCampaign );

	void INetworkListener.OnConnected( Connection channel ) => Select( channel == Connection.Local && Maps.MapState.SoloCampaign );

	void INetworkListener.OnDisconnected( Connection channel ) =>
		Select( !Application.IsDedicatedServer && !Connection.All.Any( x => x != channel && x != Connection.Local ) );

	private void Select( bool solo )
	{
		if ( Campaign.IsValid() ) Campaign.Enabled = solo;
		foreach ( var start in Multiplayer )
			if ( start.IsValid() ) start.Enabled = !solo;
	}
}

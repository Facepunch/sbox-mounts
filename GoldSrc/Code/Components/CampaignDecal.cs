namespace GoldSrc.Maps;

[Hide]
public sealed class CampaignDecal : Component, Component.INetworkListener
{
	protected override void OnStart() => SetVisible( MapState.SoloCampaign );

	void INetworkListener.OnConnected( Connection channel ) => SetVisible( channel == Connection.Local && MapState.SoloCampaign );

	void INetworkListener.OnDisconnected( Connection channel ) =>
		SetVisible( Networking.IsHost && !Application.IsDedicatedServer && !Connection.All.Any( x => x != channel && x != Connection.Local ) );

	private void SetVisible( bool visible )
	{
		if ( GetComponent<Decal>( true ) is { } decal ) decal.Enabled = visible;
	}
}

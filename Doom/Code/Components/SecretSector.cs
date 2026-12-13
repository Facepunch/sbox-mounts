namespace Doom;

[Title( "Secret Sector" )]
public sealed class SecretSector : Component, Component.ITriggerListener
{
	[Sync( SyncFlags.FromHost )] public bool Discovered { get; private set; }

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || Discovered || other.IsTrigger ) return;
		if ( other.GetComponentInParent<PlayerController>() is not { } player ) return;

		Discovered = true;
		using var recipient = player.Network.Owner is { } owner ? Rpc.FilterInclude( owner ) : null;
		Announce();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void Announce()
	{
		if ( !Application.IsHeadless ) Sandbox.Platform.Chat.AddText( "You found a secret area!" );
	}
}

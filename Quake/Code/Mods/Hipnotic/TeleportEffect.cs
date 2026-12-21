namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class TeleportEffect : Component
{
	[Property] public Color32[] Colors { get; set; }
	[Property] public string Sound { get; set; }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void Activate()
	{
		if ( Application.IsHeadless ) return;
		if ( Colors is { Length: > 0 } ) Splash.Teleport( WorldPosition, Colors );
		MapAudio.PlayLocal( Sound, WorldPosition, 1 );
	}
}

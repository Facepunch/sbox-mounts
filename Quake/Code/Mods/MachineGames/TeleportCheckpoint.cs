namespace Quake.Mods.MachineGames;

[Hide]
public sealed class TeleportCheckpoint : Component
{
	[Property] public Teleporter[] Portals { get; set; } = [];
	[Property] public GameObject Destination { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost || !Destination.IsValid() ) return;
		foreach ( var portal in Portals )
			if ( portal.IsValid() ) portal.Destination = Destination;
	}
}

namespace Quake.Mods.Copper;

[Hide]
public sealed class CoopStart : Component
{
	[Property] public SpawnPoint Point { get; set; }
	[Property] public bool AwaitingUse { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost || !AwaitingUse || !Point.IsValid() ) return;
		AwaitingUse = false;
		Point.Enabled = true;
	}

	internal void Toggle()
	{
		if ( Networking.IsHost && Point.IsValid() ) Point.Enabled = !Point.Enabled;
	}
}

namespace Quake.Mods.Mg3;

[Hide]
public sealed class LavaSuit : Powerup
{
	internal static readonly ArtifactItem Item = new( Artifact.LavaSuit, player => player.GetOrAddComponent<LavaSuit>(), "Lava Suit", "progs/lavasuit.mdl", "items/lava_suit.prefab", "items/suit", "items/suit2" );
}

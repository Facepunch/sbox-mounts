namespace Quake.Mods.Copper;

[Hide]
public sealed class PathCorner : Component
{
	[Property] public PathCorner[] Next { get; set; }
	[Property] public PathCorner[] PatrolTargets { get; set; }
	[Property] public float Yaw { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public Doo Arrival { get; set; }
	internal bool Locked { get; set; }
}

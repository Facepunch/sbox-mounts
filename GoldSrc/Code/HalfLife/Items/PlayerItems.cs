namespace GoldSrc.HalfLife;

public sealed class PlayerItems : Component
{
	[Property, Sync( SyncFlags.FromHost )] public int Antidotes { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int SecurityCards { get; set; }
}

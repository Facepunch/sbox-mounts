namespace Quake.Mods.Mg3;

[Hide]
public sealed class AmmoUpgrades : Component, IAmmoCapacity
{
	[Sync( SyncFlags.FromHost )] public NetDictionary<string, int> Flags { get; set; } = new();

	[Sync( SyncFlags.FromHost )] private NetDictionary<string, int> BaseLimits { get; set; } = new();

	internal void Configure( BaseAmmoResource[] pools )
	{
		foreach ( var pool in pools )
		{
			int index = System.Array.FindIndex( Ammo.Types, a => pool.ResourcePath.EndsWith( "/" + a.Pool, System.StringComparison.Ordinal ) );
			if ( index >= 0 ) BaseLimits[pool.ResourcePath] = index switch { 0 => 50, 1 => 100, 2 => 20, _ => 100 };
		}
	}

	public int Limit( BaseAmmoResource pool )
	{
		int flags = Flags.GetValueOrDefault( pool.ResourcePath );
		return BaseLimits.GetValueOrDefault( pool.ResourcePath, pool.MaxReserve ) + 10 * System.Numerics.BitOperations.PopCount( (uint)flags );
	}
}

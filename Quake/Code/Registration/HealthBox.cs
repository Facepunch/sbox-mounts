namespace Quake;

internal sealed record HealthBox( string Title, string Box, string Sound, int Amount )
{
	private static readonly HealthBox Rotten = new( "Rotten health", "b_bh10", "r_item1", 15 );
	private static readonly HealthBox Normal = new( "Health", "b_bh25", "health1", 25 );
	private static readonly HealthBox Mega = new( "Megahealth", "b_bh100", "r_item2", 100 );
	internal static readonly HealthBox[] Types = [Rotten, Normal, Mega];
	internal static HealthBox FromFlags( int flags ) => (flags & 1) != 0 ? Rotten : (flags & 2) != 0 ? Mega : Normal;
	internal string Model => $"maps/{Box}.bsp";
	internal string Prefab => $"items/{Box}.prefab";
}

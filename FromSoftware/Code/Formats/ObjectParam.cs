namespace FromSoftware;

/// <summary>The game's table of objects: how much each of them withstands.</summary>
static class ObjectParam
{
	const int RowSize = 16;

	/// <summary>What has this much health or more does not break. What takes less than this to dent breaks at any blow, and the rest only when a script says so.</summary>
	const int Unbreakable = 100, Sturdy = 50;

	/// <summary>The numbers of the objects that break at any blow, such as crates and pots.</summary>
	public static HashSet<int> ReadFragile( ArchiveData data ) => [.. Param.Rows( data, "ObjectParam", RowSize )
		.Where( x => data.Int16( x.Place ) is > 0 and < Unbreakable && data.UInt16( x.Place + 2 ) < Sturdy ).Select( x => x.Number )];
}

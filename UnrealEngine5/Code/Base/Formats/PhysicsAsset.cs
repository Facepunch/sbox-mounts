namespace UnrealEngine5;

/// <summary>Collision pairs use indices into SkeletalBodySetups, not package export indices.</summary>
internal sealed class PhysicsAsset
{
	public int[] Bodies = [];
	public int[] Constraints = [];
	public readonly HashSet<(int, int)> Exclusions = [];

	public PhysicsAsset( PackageData package )
	{
		var r = package.Open( package.Root );
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0: r.SkipArray( 4 ); break; // Bounds bodies
				case 1: Bodies = r.ReadIndices(); break;
				case 2: Constraints = r.ReadIndices(); break;
				case 3:
					foreach ( int setting in r.Properties() ) r.Take( setting == 6 ? 1 : 4 );
					break;
				case 7: r.Int32(); break; // Thumbnail info
				default: throw new NotSupportedException( $"Physics asset property {field}." );
			}
		}

		if ( r.Int32() != 0 ) r.Take( 16 ); // Object GUID
		int count = r.Count( 12 );
		for ( int i = 0; i < count; i++ )
		{
			int a = r.Int32(), b = r.Int32();
			r.Int32(); // UE tests key membership, the serialized bool is unused.
			if ( (uint)a < Bodies.Length && (uint)b < Bodies.Length && a != b )
				Exclusions.Add( a < b ? (a, b) : (b, a) );
		}
	}
}

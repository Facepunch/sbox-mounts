namespace UnrealEngine5;

/// <summary>Cooked blend spaces keep the animation, parameter coordinates and play rate per sample.</summary>
internal sealed class BlendSpaceData
{
	public readonly record struct Sample( string Animation, Vector2 Point, float Rate );
	public readonly record struct Axis( string Name, float Min, float Max );

	public readonly Sample[] Samples;
	public readonly Axis[] Axes = [new( "X", 0, 100 ), new( "Y", 0, 100 )];
	public readonly List<int> Triangles = new();
	public string Skeleton;
	public bool MeshSpace;

	public BlendSpaceData( PackageData package )
	{
		int extra = package.Class( package.Root ) == "BlendSpace1D" ? 1 : 0;
		var r = package.Open( package.Root );
		foreach ( int field in r.Properties() )
		{
			switch ( field - extra )
			{
				case 0: MeshSpace = r.Byte() != 0; break;
				case 1: case 2: case 3:
					foreach ( int p in r.Properties() ) r.Take( p == 3 ? 1 : 4 );
					break;
				case 4: case 8: r.Float(); break;
				case 10: r.Byte(); break;
				case 14:
					Samples = new Sample[r.Count( 2 )];
					for ( int i = 0; i < Samples.Length; i++ )
					{
						string clip = null;
						var point = Vector2.Zero;
						float rate = 1;
						foreach ( int p in r.Properties() )
						{
							if ( p == 0 ) clip = package.Reference( r.Int32() );
							else if ( p == 1 )
							{
								point = new Vector2( r.Double(), r.Double() );
								r.Double();
							}
							else rate = r.Float();
						}
						Samples[i] = new( clip, point, rate );
					}
					break;
				case 15: SkipElements( r ); break; // Legacy grid weights
				case 16:
					foreach ( int p in r.Properties() )
						if ( p == 0 ) SkipElements( r ); else ReadTriangles( r );
					break;
				case 17: case 18:
					ref var axis = ref Axes[field - extra - 17];
					foreach ( int p in r.Properties() )
					{
						if ( p == 0 ) axis = axis with { Name = r.String() };
						else if ( p == 1 ) axis = axis with { Min = r.Float() };
						else if ( p == 2 ) axis = axis with { Max = r.Float() };
						else r.Take( p == 3 ? 4 : 1 );
					}
					break;
				case 21: r.SkipArray( 4 ); break;
				case 22: Skeleton = package.Reference( r.Int32() ); break;
				default: throw new NotSupportedException( $"Unsupported blend space field {field}." );
			}
		}
	}

	static void SkipElements( UnrealReader r )
	{
		int count = r.Count( 2 );
		for ( int i = 0; i < count; i++ )
			foreach ( int _ in r.Properties() ) r.Int32();
	}

	void ReadTriangles( UnrealReader r )
	{
		int count = r.Count( 2 );
		for ( int i = 0; i < count; i++ )
		{
			Triangles.AddRange( [0, 0, 0] );
			foreach ( int field in r.Properties() )
			{
				if ( field < 3 ) Triangles[i * 3 + field] = r.Int32();
				else if ( field < 6 ) r.Take( 16 );
				else foreach ( int edge in r.Properties() ) r.Take( edge == 0 ? 16 : 4 );
			}
		}
	}
}

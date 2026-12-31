namespace UnrealEngine5;

internal sealed partial class MeshData
{
	void ReadStatic( PackageData package, UnrealReader r )
	{
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 1: r.Take( 8 ); break;
				case 2:
					Materials = new string[r.Count( 2 )];
					for ( int i = 0; i < Materials.Length; i++ )
					{
						foreach ( int slot in r.Properties() )
						{
							switch ( slot )
							{
								case 0: Materials[i] = package.Reference( r.Int32() ); break;
								case 1 or 2: r.Take( 8 ); break;
								case 3:
									foreach ( int value in r.Properties() ) r.Take( value < 2 ? 1 : 4 );
									break;
								default: throw Unsupported( slot );
							}
						}
					}
					break;
				case 3 or 4 or 5 or 6: r.Take( 4 ); break;
				case 8: CollisionLod = r.Int32(); break;
				case >= 9 and <= 18: r.Byte(); break;
				case 19 or 24: r.SkipArray( 4 ); break;
				case 20 or 21: r.Take( 24 ); break;
				case 22:
					foreach ( int value in r.Properties() ) r.Take( value == 2 ? 8 : 24 );
					break;
				default: throw Unsupported( field );
			}
		}

		BeginCooked( r );
		if ( r.Int32() == 0 ) throw new InvalidDataException( "Uncooked static mesh." );
		Body = r.Int32();
		r.Take( 20 ); // Nav collision and lighting GUID
		Sockets = r.ReadIndices();
		Levels = new Lod[r.Count( 6 )];
		for ( int i = 0; i < Levels.Length; i++ ) Levels[i] = StaticLod( r );

		// Optional Nanite, card and distance field data precede the bounds. Work back
		// from the material table, allowing for the cooked UE 5.1 SpeedTree wind data.
		const int speedTreeWindBytes = 1472;
		if ( !ReadStaticBounds( r, 0 ) ) ReadStaticBounds( r, speedTreeWindBytes );
	}

	bool ReadStaticBounds( UnrealReader data, int windBytes )
	{
		int tail = 8 + 4 + 8 * 8 + 4 + windBytes + 4 + Materials.Length * 36;
		if ( data.Remaining < tail ) return false;
		var r = data.At( data.Remaining - tail );
		float radius = r.Double() / 2.54f;
		if ( !float.IsFinite( radius ) || radius <= 0 || r.Int32() is not (0 or 1) ) return false;
		Span<float> sizes = stackalloc float[8];
		for ( int i = 0; i < 8; i++ )
		{
			if ( r.Int32() != 1 ) return false;
			sizes[i] = r.Float();
		}
		if ( r.Int32() != (windBytes == 0 ? 0 : 1) ) return false;
		r.Take( windBytes );
		if ( r.Int32() != Materials.Length ) return false;

		Radius = radius;
		for ( int i = 0; i < Math.Min( Levels.Length, sizes.Length ); i++ )
			Levels[i].ScreenSize = sizes[i];
		return true;
	}

	static Lod StaticLod( UnrealReader r )
	{
		r.Take( 2 );
		var lod = new Lod { Sections = new Section[r.Count( 40 )] };
		for ( int i = 0; i < lod.Sections.Length; i++ )
		{
			var section = new Section
			{
				Material = r.Int32(),
				FirstIndex = r.Int32(),
				Triangles = r.Int32(),
				FirstVertex = r.Int32()
			};
			section.VertexCount = r.Int32() - section.FirstVertex + 1;
			section.Collision = r.Int32() != 0;
			r.Take( 16 ); // Shadow, visibility and distance field flags
			lod.Sections[i] = section;
		}

		r.Float(); // Maximum deviation
		if ( r.Int32() != 0 || r.Int32() == 0 ) throw new NotSupportedException( "Expected inline static mesh buffers." );
		r.Byte();
		int stripped = r.Byte();
		lod.ReadVertices( r );
		lod.ReadColors( r );
		lod.IndexSize = r.Int32() != 0 ? 4 : 2;
		lod.Indices = r.Buffer( 1 );
		r.Int32(); // Expand 16-bit indices on load

		// Depth-only and optional reversed index buffers.
		int extra = (stripped & 4) == 0 ? 3 : 1;
		for ( int i = 0; i < extra; i++ )
		{
			r.Int32();
			r.Buffer( 1 );
			r.Int32();
		}
		if ( (stripped & 8) == 0 ) r.Buffer( 1 );
		for ( int i = 0; i <= lod.Sections.Length; i++ ) SkipSampler( r );
		r.Take( 12 ); // Serialized buffer sizes
		return lod;
	}
}

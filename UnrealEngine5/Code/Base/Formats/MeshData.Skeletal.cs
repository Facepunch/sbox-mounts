namespace UnrealEngine5;

internal sealed partial class MeshData
{
	internal static Bone[] ReadBones( PackageData package, UnrealReader r )
	{
		var bones = new Bone[r.Count( 12 )];
		for ( int i = 0; i < bones.Length; i++ )
		{
			string name = package.Name( r );
			int parent = r.Int32();
			if ( parent < -1 || parent >= i ) throw new InvalidDataException( "Invalid bone hierarchy." );
			bones[i] = new( name, parent, default );
		}

		if ( r.Int32() != bones.Length ) throw new InvalidDataException( "Invalid reference pose." );
		for ( int i = 0; i < bones.Length; i++ )
		{
			var rotation = r.Quaternion();
			var position = r.Position3();
			var scale = new Vector3( r.Double(), r.Double(), r.Double() );
			ref var bone = ref bones[i];
			// Runtime meshes use a model-space inverse bind pose. Compose the reference
			// hierarchy once, including inherited scale in the child positions.
			var local = new Transform( position, rotation, scale );
			bone.Pose = bone.Parent < 0 ? local : bones[bone.Parent].Pose.ToWorld( local );
		}

		r.SkipArray( 12 ); // Name to bone index
		return bones;
	}

	void ReadSkeletal( PackageData package, UnrealReader r )
	{
		bool colors = false;
		string[] morphs = [];
		(float Size, int[] Remap)[] infoByLod = [];
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0: Skeleton = package.Reference( r.Int32() ); break;
				case 26: r.Int32(); break; // Post-process blueprint
				case 7:
					infoByLod = new (float, int[])[r.Count( 2 )];
					for ( int i = 0; i < infoByLod.Length; i++ ) infoByLod[i] = ReadLodInfo( r );
					break;
				case 15: r.Byte(); break;
				case 16: colors = r.Byte() != 0; break;
				case 19: Physics = package.Reference( r.Int32() ); break;
				case 25:
					morphs = new string[r.Count( 4 )];
					for ( int i = 0; i < morphs.Length; i++ ) morphs[i] = package.ObjectName( r.Int32() );
					break;
				case 27: r.SkipArray( 4 ); break;
				case 28:
					foreach ( int info in r.Properties() )
					{
						if ( info != 1 ) throw Unsupported( info );
						foreach ( int built in r.Properties() )
						{
							if ( built != 0 ) throw Unsupported( built );
							int count = r.Count( 12 );
							for ( int i = 0; i < count; i++ ) SkipSampler( r );
						}
					}
					break;
				case 30: Sockets = r.ReadIndices(); break;
				default: throw Unsupported( field );
			}
		}

		BeginCooked( r );
		r.Take( 48 ); // Imported bounds center and extents
		Radius = r.Double() / 2.54f;
		Materials = new string[r.Count( 40 )];
		for ( int i = 0; i < Materials.Length; i++ )
		{
			Materials[i] = package.Reference( r.Int32() );
			r.Take( 36 ); // Slot name and UV channel info
		}

		Bones = ReadBones( package, r );
		if ( r.Int32() == 0 ) throw new InvalidDataException( "Uncooked skeletal mesh." );
		Levels = new Lod[r.Count( 10 )];
		for ( int i = 0; i < Levels.Length; i++ )
		{
			var info = i < infoByLod.Length ? infoByLod[i] : default;
			Levels[i] = SkeletalLod( r, colors, morphs, info.Remap );
			Levels[i].ScreenSize = info.Size;
		}
	}

	static (float, int[]) ReadLodInfo( UnrealReader r )
	{
		float size = 0;
		int[] remap = null;
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0: r.Int32(); size = r.Float(); break;
				case 1 or 8 or 13: r.Float(); break;
				case 2: remap = r.ReadIndices(); break;
				case 3:
					foreach ( int setting in r.Properties() ) r.Take( setting < 8 ? 1 : 4 );
					break;
				case 4:
					foreach ( int setting in r.Properties() )
						r.Take( setting is >= 1 and <= 5 or >= 13 and <= 15 or 18 or 21 ? 4 : 1 );
					break;
				case 5:
					int bones = r.Count( 2 );
					for ( int i = 0; i < bones; i++ )
						foreach ( int _ in r.Properties() ) r.Take( 8 );
					break;
				case 11: r.String(); break;
				case >= 14 and <= 17: r.Byte(); break;
				default: throw Unsupported( field );
			}
		}
		return (size, remap);
	}

	static Lod SkeletalLod( UnrealReader r, bool colors, string[] morphs, int[] remap )
	{
		r.Take( 2 );
		if ( r.Int32() != 0 || r.Int32() == 0 ) throw new NotSupportedException( "Expected inline skeletal mesh buffers." );
		r.SkipArray( 2 ); // Required bones
		bool hasCloth = false;
		var lod = new Lod { Sections = new Section[r.Count( 2 )] };
		for ( int i = 0; i < lod.Sections.Length; i++ )
		{
			r.Byte();
			int stripped = r.Byte();
			var section = new Section { Material = r.UInt16(), FirstIndex = r.Int32(), Triangles = r.Int32() };
			if ( remap is not null && i < remap.Length && remap[i] >= 0 ) section.Material = remap[i];
			r.Take( 13 ); // Tangent recomputation, shadow and visibility
			section.FirstVertex = r.Int32();
			int cloth = r.Count( 4 );
			for ( int j = 0; j < cloth; j++ )
			{
				int mappings = r.Count( 64 );
				hasCloth |= mappings > 0;
				r.Take( mappings * 64 );
			}

			section.Bones = new ushort[r.Count( 2 )];
			for ( int j = 0; j < section.Bones.Length; j++ ) section.Bones[j] = r.UInt16();
			section.VertexCount = r.Int32();
			r.Take( 26 ); // Influence limit and clothing asset
			if ( (stripped & 1) == 0 )
			{
				r.SkipArray( 4 ); // Duplicated vertices
				r.SkipArray( 8 );
			}
			if ( r.Int32() != 0 ) section.Triangles = 0; // Disabled
			lod.Sections[i] = section;
		}

		r.SkipArray( 2 ); // Active bones
		int bytes = r.Count();
		int start = r.Position;
		r.Take( 2 );
		lod.IndexSize = r.Byte();
		if ( lod.IndexSize is not (2 or 4) ) throw new InvalidDataException( "Invalid index size." );
		lod.Indices = r.Buffer( lod.IndexSize );
		lod.ReadVertices( r );

		r.Take( 2 );
		bool variable = r.Int32() != 0;
		lod.Influences = r.Int32();
		int weights = r.Int32();
		int vertices = r.Int32();
		if ( r.Int32() != 0 || variable || lod.Influences is not (4 or 8) )
			throw new NotSupportedException( "Unsupported skin weight layout." );
		lod.Weights = r.Buffer( 1 );
		if ( vertices != lod.Positions.Length / 12 || weights != vertices * lod.Influences || lod.Weights.Length != weights * 2 )
			throw new InvalidDataException( "Invalid skin weights." );
		r.Take( 6 ); // Lookup table strip flags and vertex count
		r.Buffer( 4 );
		if ( colors ) lod.ReadColors( r );
		if ( hasCloth && (r.UInt16() & 2) == 0 )
		{
			r.SkipArray( r.Int32() );
			r.SkipArray( 12 );
		}
		if ( r.Int32() != 0 ) throw new NotSupportedException( "Alternate skin weight profiles." );
		r.SkipArray( 1 ); // Ray tracing data
		if ( r.Int32() != 0 ) ReadMorphs( r, lod, morphs );
		if ( r.Position - start != bytes ) throw new InvalidDataException( "Invalid skeletal buffer size." );
		return lod;
	}
}

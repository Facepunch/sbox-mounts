namespace UnrealEngine5;

internal sealed class SkeletonData
{
	public readonly MeshData.Bone[] Bones;
	public readonly byte[] TranslationModes;
	public readonly int VirtualBoneCount;
	public readonly Transform[] Local;
	public readonly Dictionary<string, string> Curves = new( StringComparer.OrdinalIgnoreCase );

	public SkeletonData( PackageData package )
	{
		var r = package.Open( package.Root );
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0:
					TranslationModes = new byte[r.Count( 2 )];
					for ( int i = 0; i < TranslationModes.Length; i++ )
					{
						foreach ( int property in r.Properties() )
						{
							if ( property != 2 ) throw new InvalidDataException( "Unexpected bone property." );
							TranslationModes[i] = r.Byte();
						}
					}
					break;
				case 2: r.Take( 16 ); break; // Virtual bone GUID
				case 3:
					VirtualBoneCount = r.Count( 2 );
					for ( int i = 0; i < VirtualBoneCount; i++ )
						foreach ( int _ in r.Properties() ) r.Take( 8 );
					break;
				case 4: r.SkipArray( 20 ); break; // Compatible skeleton paths
				case 5: case 7: case 9: r.SkipArray( 4 ); break;
				case 8:
					int groups = r.Count( 2 );
					for ( int i = 0; i < groups; i++ )
						foreach ( int slot in r.Properties() )
							if ( slot == 0 ) r.Take( 8 ); else r.SkipArray( 8 );
					break;
				default: throw new NotSupportedException( $"Unsupported skeleton field {field}." );
			}
		}

		r.Int32(); // Object GUID flag
		Bones = MeshData.ReadBones( package, r );
		if ( Bones.Length != TranslationModes?.Length ) throw new InvalidDataException( "Invalid bone tree." );
		Local = new Transform[Bones.Length];
		for ( int i = 0; i < Bones.Length; i++ )
		{
			var bone = Bones[i];
			Local[i] = bone.Parent < 0 ? bone.Bind : Bones[bone.Parent].Bind.ToLocal( bone.Bind );
		}

		int sources = r.Count( 20 );
		for ( int i = 0; i < sources; i++ )
		{
			r.Take( 16 );
			r.SkipArray( 80 );
		}
		r.Take( 16 ); // Skeleton GUID
		int sets = r.Count( 12 );
		for ( int i = 0; i < sets; i++ )
		{
			var set = package.Name( r );
			int curves = r.Count( 21 );
			for ( int j = 0; j < curves; j++ )
			{
				var name = package.Name( r );
				bool material = r.Int32() != 0;
				bool morph = r.Int32() != 0;
				r.SkipArray( 8 ); // Linked bones
				r.Byte();
				if ( set == "AnimationCurves" ) Curves.Add( name, morph ? "MorphChannel" : material ? "Material" : set );
			}
		}
	}
}

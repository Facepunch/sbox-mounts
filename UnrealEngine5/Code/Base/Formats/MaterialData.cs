namespace UnrealEngine5;

/// <summary>Cooked material instance overrides. A child only replaces the parameters it sets.</summary>
internal sealed class MaterialData
{
	public string Parent, Master, PhysicalMaterial;
	public int Blend;
	public bool TwoSided;
	public float Cutoff = 1f / 3;
	bool overrideBlend, overrideCutoff, overrideSides;
	public string[] Defaults = [];
	public readonly Dictionary<string, string> Textures = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, float> Scalars = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, Vector4> Vectors = new( StringComparer.OrdinalIgnoreCase );

	public MaterialData( PackageData package )
	{
		var r = package.Open( package.Root );
		if ( package.Class( package.Root ) == "Material" )
		{
			Master = package.ObjectName( package.Root );
			Defaults = package.TextureReferences().ToArray();
			ReadBase( r, package );
			return;
		}
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 1: PhysicalMaterial = package.Reference( r.Int32() ); break;
				case <= 9: r.Int32(); break; // Physical material mask and its slots
				case 10: Parent = package.Reference( r.Int32() ); break;
				case 11:
					r.Take( 16 ); // Nanite override asset path
					r.String();
					r.Take( 8 );
					break;
				case 12 or 13: r.Byte(); break;
				case 14 or 15 or 17 or 18:
					ReadParameters( r, package, field );
					break;
				case 20:
					foreach ( int property in r.Properties() )
					{
						switch ( property )
						{
							case 0: overrideCutoff = r.Byte() != 0; break;
							case 1: overrideBlend = r.Byte() != 0; break;
							case 5: overrideSides = r.Byte() != 0; break;
							case 7: TwoSided = r.Byte() != 0; break;
							case 11: Blend = r.Byte(); break;
							case 13: Cutoff = r.Float(); break;
							default: r.Byte(); break;
						}
					}
					break;
				default:
					if ( field > 20 ) return; // Lighting, streaming and user data
					throw new NotSupportedException( $"Material instance property {field}." );
			}
		}
	}

	void ReadBase( UnrealReader r, PackageData package )
	{
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0: PhysicalMaterial = package.Reference( r.Int32() ); break;
				case <= 9 or 17: r.Int32(); break;
				case 10: r.SkipArray( 4 ); break;
				case 12: Blend = r.Byte(); break;
				case 16: r.Take( 16 ); r.String(); r.Take( 8 ); break;
				case 20:
					foreach ( int _ in r.Properties() ) r.UInt16();
					break;
				case 21: Cutoff = r.Float(); break;
				case 26: TwoSided = r.Byte() != 0; break;
				case > 26: return;
				default: r.Byte(); break;
			}
		}
	}

	void ReadParameters( UnrealReader r, PackageData package, int kind )
	{
		int count = r.Count( 2 );
		for ( int i = 0; i < count; i++ )
		{
			string name = null, texture = null;
			float scalar = 0;
			Vector4 vector = default;
			foreach ( int field in r.Properties() )
			{
				if ( field == 0 )
				{
					foreach ( int info in r.Properties() )
					{
						if ( info == 0 ) name = package.Name( r );
						else r.Take( info == 1 ? 1 : 4 );
					}
				}
				else if ( field == 1 )
				{
					switch ( kind )
					{
						case 14: scalar = r.Float(); break;
						case 15: vector = new( r.Float(), r.Float(), r.Float(), r.Float() ); break;
						case 17: texture = package.Reference( r.Int32() ); break;
						case 18: r.Int32(); break; // Runtime virtual texture
					}
				}
				else r.Take( 16 ); // Parameter GUID
			}

			// A zeroed parameter value may be omitted by unversioned serialization.
			// The named entry still overrides the parent's value.
			if ( name is null ) continue;
			switch ( kind )
			{
				case 14: Scalars[name] = scalar; break;
				case 15: Vectors[name] = vector; break;
				case 17: Textures[name] = texture; break;
			}
		}
	}

	public void Inherit( MaterialData parent )
	{
		Master = parent.Master;
		PhysicalMaterial ??= parent.PhysicalMaterial;
		Defaults = parent.Defaults;
		if ( !overrideBlend ) Blend = parent.Blend;
		if ( !overrideCutoff ) Cutoff = parent.Cutoff;
		if ( !overrideSides ) TwoSided = parent.TwoSided;
		foreach ( var (name, value) in parent.Textures ) Textures.TryAdd( name, value );
		foreach ( var (name, value) in parent.Vectors ) Vectors.TryAdd( name, value );
		foreach ( var (name, value) in parent.Scalars ) Scalars.TryAdd( name, value );
	}
}

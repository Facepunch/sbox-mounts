using System.Buffers.Binary;

namespace UnrealEngine5;

/// <summary>BodySetup's authored simple collision. Triangle collision comes from the specified render LOD.</summary>
internal sealed class BodyData
{
	internal sealed class Shape
	{
		public Vector3 Center, Size = Vector3.Zero;
		public Rotation Rotation = Rotation.Identity;
		public Vector3[] Points = [];
		public int Kind;
		public bool ContributesToMass = true;
		public float HullVolume;

		public float Volume => Kind switch
		{
			0 => new Sphere( Center, Size.x ).Volume,
			1 => Size.x * Size.y * Size.z,
			2 => new Capsule( Vector3.Zero, Vector3.Up * Size.y, Size.x ).Volume,
			_ => HullVolume
		};
	}

	public string Bone, PhysicalMaterial, MaterialOverride;
	public bool Complex, Disabled, Kinematic;
	public float Mass;
	public float MassScale = 1;
	public readonly List<Shape> Shapes = [];

	// Unreal raises the solid mass in kg to a material-specific power, then scales
	// the result per body. Explicit mass overrides bypass both steps.
	public float CalculateMass( float density, float power )
	{
		if ( Mass > 0 ) return Mass;
		float volume = 0;
		foreach ( var shape in Shapes )
		{
			if ( !shape.ContributesToMass ) continue;
			float part = shape.Volume;
			if ( part <= 0 ) return 0; // Leave incomplete hulls to the engine.
			volume += part;
		}
		if ( volume <= 0 ) return 0;

		const float metersPerInch = 0.0254f;
		float kg = volume * (metersPerInch * metersPerInch * metersPerInch) * Math.Max( density, 0.09f );
		return Math.Max( 0.001f, MathF.Pow( kg, Math.Clamp( power, float.Epsilon, 1f ) ) * MassScale );
	}

	public BodyData( PackageData data, int index, bool skeletal )
	{
		var r = data.Open( index );
		foreach ( int property in r.Properties() )
		{
			int field = property - (skeletal ? 2 : 0);
			switch ( field )
			{
				case 0:
					foreach ( int kind in r.Properties() )
					{
						int count = r.Count( 2 );
						for ( int i = 0; i < count; i++ ) ReadShape( r, kind );
					}
					break;
				case 15: Kinematic = r.Byte() == 1; break;
				case >= 1 and <= 9 or 17: r.Byte(); break;
				case 10: PhysicalMaterial = data.Reference( r.Int32() ); break;
				case 11:
					foreach ( int slope in r.Properties() ) r.Take( slope == 0 ? 1 : 4 );
					break;
				case 12: ReadInstance( r, data ); break;
				case 13: r.Take( 24 ); break; // Build scale already applied to the aggregate
				case 14: Bone = data.Name( r ); break;
				case 16: Complex = r.Byte() == 3; break;
				default: throw new NotSupportedException( $"BodySetup property {property}." );
			}
		}
	}

	void ReadInstance( UnrealReader r, PackageData data )
	{
		bool useMass = false;
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 1: Disabled = r.Byte() == 0; break;
				case <= 20: r.Byte(); break;
				case 21: r.Take( 8 ); break;
				case 24:
					foreach ( int _ in r.Properties() )
					{
						int count = r.Count( 2 );
						for ( int i = 0; i < count; i++ )
							foreach ( int channel in r.Properties() ) r.Take( channel == 0 ? 8 : 1 );
					}
					break;
				case 26: Mass = r.Float(); break;
				case 34: MaterialOverride = data.Reference( r.Int32() ); break;
				case 31: MassScale = r.Float(); break;
				case 35: r.Take( 4 ); break;
				case 40: useMass = r.Byte() != 0; break;
				default: throw new NotSupportedException( $"BodyInstance property {field}." );
			}
		}
		if ( !useMass ) Mass = 0;
	}

	void ReadShape( UnrealReader r, int kind )
	{
		var shape = new Shape { Kind = kind };
		ReadOnlySpan<byte> triangles = default;
		bool enabled = true;
		int common = kind switch { 0 => 2, 1 => 5, 2 or 3 => 4, _ => throw new NotSupportedException( $"Collision shape {kind}." ) };
		var fields = r.Properties();
		while ( fields.MoveNext( includeZeros: true ) )
		{
			int field = fields.Current;
			if ( fields.IsZero )
			{
				if ( field == common + 2 ) shape.ContributesToMass = false;
				if ( field == common + 3 ) enabled = false;
				continue;
			}
			if ( field >= common )
			{
				switch ( field - common )
				{
					case 0: r.Float(); break;
					case 1: r.Take( 8 ); break;
					case 2: shape.ContributesToMass = r.Byte() != 0; break;
					case 3: enabled = r.Byte() != 0; break;
				}
			}
			else if ( kind == 3 )
			{
				switch ( field )
				{
					case 0:
						shape.Points = new Vector3[r.Count( 24 )];
						for ( int i = 0; i < shape.Points.Length; i++ ) shape.Points[i] = r.Position3();
						break;
					case 1: triangles = r.Take( r.Count( 4 ) * 4 ); break;
					case 2: r.Take( 49 ); break; // Bounding box
					case 3:
						foreach ( int part in r.Properties() )
						{
							if ( part == 0 ) shape.Rotation = r.Quaternion();
							if ( part == 1 ) shape.Center = r.Position3();
							if ( part == 2 )
							{
								var scale = new Vector3( r.Double(), r.Double(), r.Double() );
								for ( int i = 0; i < shape.Points.Length; i++ ) shape.Points[i] *= scale;
							}
						}
						break;
				}
			}
			else if ( field == 0 ) shape.Center = r.Position3();
			else if ( field == 1 && kind != 0 ) shape.Rotation = r.Rotator();
			else shape.Size[field - (kind == 0 ? 1 : 2)] = r.Float() / 2.54f;
		}
		if ( !enabled || (kind == 3 && shape.Points.Length < 4) ) return;
		if ( kind == 3 && shape.ContributesToMass ) shape.HullVolume = ConvexVolume( shape.Points, triangles );
		Shapes.Add( shape );
	}

	// Sum tetrahedra from a hull vertex to each face. Using an interior or
	// boundary point makes this insensitive to the winding of the cooked faces.
	static float ConvexVolume( Vector3[] points, ReadOnlySpan<byte> indices )
	{
		var origin = points[0];
		float Tetrahedron( int a, int b, int c ) =>
			MathF.Abs( (points[a] - origin).Dot( (points[b] - origin).Cross( points[c] - origin ) ) );

		if ( points.Length == 4 ) return Tetrahedron( 1, 2, 3 ) / 6;
		if ( indices.Length % 12 != 0 ) throw new InvalidDataException( "Invalid convex triangle count." );
		float sum = 0;
		for ( ; !indices.IsEmpty; indices = indices[12..] )
		{
			sum += Tetrahedron( BinaryPrimitives.ReadInt32LittleEndian( indices ),
				BinaryPrimitives.ReadInt32LittleEndian( indices[4..] ), BinaryPrimitives.ReadInt32LittleEndian( indices[8..] ) );
		}
		return sum / 6;
	}
}

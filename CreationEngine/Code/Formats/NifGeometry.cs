namespace CreationEngine.Formats;

/// <summary>
/// Geometry as it's laid out by more than one game.
/// </summary>
public static class NifGeometry
{
	const int Influences = 4;

	[Flags]
	enum VertexFlags
	{
		Position = 1 << 0,
		TexCoord = 1 << 1,
		Normal = 1 << 3,
		Tangent = 1 << 4,
		Color = 1 << 5,
		Skin = 1 << 6,
		Eye = 1 << 8,
	}

	/// <param name="reader">Reads the vertices, and then the triangles.</param>
	/// <param name="shape">The shape they belong to.</param>
	/// <param name="description">What each vertex has.</param>
	/// <param name="vertices">How many vertices there are.</param>
	/// <param name="triangles">How many triangles there are.</param>
	/// <param name="positions">Where the vertices are, if they don't have that themselves.</param>
	public static NifShape ReadVertices( ref NifReader reader, NifShape shape, ulong description, int vertices, int triangles, Vector3[] positions = null )
	{
		var flags = (VertexFlags)(description >> 44);
		bool hasPosition = positions is null;
		if ( hasPosition ? (flags & VertexFlags.Position) == 0 : positions.Length < vertices )
			return null;

		int stride = (int)(description & 15) * 4;
		int Offset( int attribute ) => (int)(description >> (attribute * 4) & 15) * 4;
		int texCoord = Offset( 2 ), normal = Offset( 4 ), tangent = Offset( 5 ), color = Offset( 6 ), skin = Offset( 7 ), eye = Offset( 9 );
		bool hasTexCoord = (flags & VertexFlags.TexCoord) != 0;
		bool hasNormal = (flags & VertexFlags.Normal) != 0;
		// Part of each tangent is stored with the position.
		bool hasTangent = hasPosition && hasNormal && (flags & VertexFlags.Tangent) != 0;
		bool hasColor = (flags & VertexFlags.Color) != 0;
		bool hasSkin = (flags & VertexFlags.Skin) != 0;
		bool hasEye = (flags & VertexFlags.Eye) != 0;

		shape.Positions = new Vector3[vertices];
		if ( hasTexCoord ) shape.TexCoords = new Vector2[vertices];
		if ( hasNormal ) shape.Normals = new Vector3[vertices];
		if ( hasTangent ) (shape.TangentsU, shape.TangentsV) = (new Vector3[vertices], new Vector3[vertices]);
		if ( hasColor ) shape.Colors = new Color32[vertices];
		if ( hasSkin ) shape.Weights = new (int, float)[vertices][];
		if ( hasEye ) shape.Eyes = new float[vertices];

		for ( int i = 0; i < vertices; i++ )
		{
			var vertex = reader.Bytes( stride );
			shape.Positions[i] = hasPosition ? new( Single( vertex, 0 ), Single( vertex, 4 ), Single( vertex, 8 ) ) : positions[i];
			if ( hasTexCoord )
				shape.TexCoords[i] = Finite( new( Half( vertex, texCoord ), Half( vertex, texCoord + 2 ) ) );
			if ( hasNormal )
				shape.Normals[i] = new( Signed( vertex[normal] ), Signed( vertex[normal + 1] ), Signed( vertex[normal + 2] ) );
			if ( hasTangent )
			{
				// What NIFs call the tangent runs along V, and their bitangent along U.
				shape.TangentsV[i] = new( Signed( vertex[tangent] ), Signed( vertex[tangent + 1] ), Signed( vertex[tangent + 2] ) );
				shape.TangentsU[i] = new( Single( vertex, 12 ), Signed( vertex[normal + 3] ), Signed( vertex[tangent + 3] ) );
			}
			if ( hasColor )
				shape.Colors[i] = new( vertex[color], vertex[color + 1], vertex[color + 2], vertex[color + 3] );
			if ( hasSkin )
			{
				var weights = new List<(int, float)>( Influences );
				for ( int j = 0; j < Influences; j++ )
				{
					if ( Half( vertex, skin + j * 2 ) is > 0 and var weight )
						weights.Add( (vertex[skin + Influences * 2 + j], weight) );
				}
				shape.Weights[i] = weights.ToArray();
			}
			if ( hasEye )
				shape.Eyes[i] = Single( vertex, eye );
		}

		ReadTriangles( ref reader, shape, triangles );
		return shape;

		static float Signed( byte value ) => value / 255f * 2f - 1f;
		static float Single( ReadOnlySpan<byte> vertex, int offset ) => BitConverter.ToSingle( vertex[offset..] );
		static float Half( ReadOnlySpan<byte> vertex, int offset ) => (float)BitConverter.ToHalf( vertex[offset..] );
	}

	/// <summary>
	/// Have every vertex go by the axes of the shape's own space, for normal maps that are in it.
	/// </summary>
	public static void UseModelSpace( NifShape shape )
	{
		int vertices = shape.Positions.Length;
		(shape.Normals, shape.TangentsU, shape.TangentsV) = (new Vector3[vertices], new Vector3[vertices], new Vector3[vertices]);
		Array.Fill( shape.TangentsU, new Vector3( 1, 0, 0 ) );
		Array.Fill( shape.TangentsV, new Vector3( 0, 1, 0 ) );
		Array.Fill( shape.Normals, new Vector3( 0, 0, 1 ) );
	}

	public static void ReadTriangles( ref NifReader reader, NifShape shape, int triangles )
	{
		var indices = new List<int>( triangles * 3 );
		for ( int i = 0; i < triangles; i++ )
			AddTriangle( indices, shape.Positions.Length, reader.UInt16(), reader.UInt16(), reader.UInt16() );
		shape.Indices = indices.ToArray();
	}

	/// <summary>
	/// Read triangles that are divided into runs.
	/// </summary>
	/// <param name="reader">Reads the triangles.</param>
	/// <param name="shape">The shape they belong to.</param>
	/// <param name="segments">The first triangle of each segment, and how many there are.</param>
	/// <param name="triangles">How many triangles there are.</param>
	public static void ReadTriangles( ref NifReader reader, NifShape shape, IReadOnlyList<(int First, int Count)> segments, int triangles )
	{
		var owners = new int[triangles];
		for ( int i = 0; i < segments.Count; i++ )
		{
			for ( int t = segments[i].First; t < segments[i].First + segments[i].Count && t < triangles; t++ )
				owners[t] = i;
		}

		var indices = new List<int>( triangles * 3 );
		var kept = new List<int>( triangles );
		for ( int i = 0; i < triangles; i++ )
		{
			int before = indices.Count;
			AddTriangle( indices, shape.Positions.Length, reader.UInt16(), reader.UInt16(), reader.UInt16() );
			if ( indices.Count > before )
				kept.Add( owners[i] );
		}
		(shape.Indices, shape.Segments) = (indices.ToArray(), kept.ToArray());
	}

	public static void AddTriangle( List<int> indices, int vertices, int a, int b, int c )
	{
		if ( a >= vertices || b >= vertices || c >= vertices )
			throw new InvalidDataException( "NIF triangle is outside its shape's vertices." );
		if ( a == b || b == c || c == a )
			return;
		indices.Add( a );
		indices.Add( b );
		indices.Add( c );
	}

	/// <summary>The rest of a NiGeometry, whose geometry is in a block of its own.</summary>
	public static NifShape ReadGeometry( NifFile file, ref NifReader reader )
	{
		int data = reader.Int32();
		reader.Int32(); // skin
		int materials = reader.Count( 8 );
		reader.Skip( materials * 8 ); // names and extra data
		reader.Int32(); // active material
		reader.Byte(); // needs update
		int shader = reader.Int32();
		int alpha = reader.Int32();

		if ( !file.IsBlock( data ) )
			return null;
		var shape = ReadGeometryData( file, data );
		if ( shape is null )
			return null;

		shape.ShaderProperty = shader;
		shape.AlphaProperty = alpha;
		return shape;
	}

	public static NifShape ReadGeometryData( NifFile file, int index )
	{
		var type = file.TypeOf( index );
		if ( type is not ("NiTriShapeData" or "NiTriStripsData") )
			return null;

		var reader = file.Open( index );
		reader.Int32(); // group
		int vertices = reader.UInt16();
		reader.Skip( 2 ); // keep and compress flags

		var shape = new NifShape { Positions = reader.Byte() != 0 ? Vectors( ref reader, vertices ) : new Vector3[vertices] };
		int flags = reader.UInt16();
		reader.UInt32(); // material
		if ( reader.Byte() != 0 )
		{
			shape.Normals = Vectors( ref reader, vertices );
			if ( (flags & 0x1000) != 0 )
			{
				shape.TangentsV = Vectors( ref reader, vertices );
				shape.TangentsU = Vectors( ref reader, vertices );
			}
		}

		reader.Skip( 16 ); // bounding sphere
		if ( reader.Byte() != 0 )
		{
			shape.Colors = new Color32[vertices];
			for ( int i = 0; i < vertices; i++ )
				shape.Colors[i] = reader.Color4().ToColor32();
		}
		if ( (flags & 1) != 0 )
		{
			shape.TexCoords = new Vector2[vertices];
			for ( int i = 0; i < vertices; i++ )
				shape.TexCoords[i] = Finite( reader.Vector2() );
		}
		reader.UInt16(); // consistency
		reader.Int32(); // additional data

		int triangles = reader.UInt16();
		if ( type == "NiTriShapeData" )
		{
			reader.UInt32(); // index count
			if ( reader.Byte() != 0 )
				ReadTriangles( ref reader, shape, triangles );
			return shape;
		}

		var lengths = new int[reader.UInt16()];
		for ( int i = 0; i < lengths.Length; i++ )
			lengths[i] = reader.UInt16();
		if ( reader.Byte() == 0 )
			return shape;

		var indices = new List<int>();
		foreach ( var length in lengths )
		{
			var strip = new int[length];
			for ( int i = 0; i < length; i++ )
				strip[i] = reader.UInt16();
			for ( int i = 2; i < length; i++ )
				AddTriangle( indices, vertices, strip[i - 2], strip[i - 1 + (i & 1)], strip[i - (i & 1)] );
		}
		shape.Indices = indices.ToArray();
		return shape;
	}

	/// <summary>A few vertices have no numbers for where they are on a texture.</summary>
	static Vector2 Finite( Vector2 v ) => new( float.IsFinite( v.x ) ? v.x : 0, float.IsFinite( v.y ) ? v.y : 0 );

	static Vector3[] Vectors( ref NifReader reader, int count )
	{
		var vectors = new Vector3[count];
		for ( int i = 0; i < count; i++ )
			vectors[i] = reader.Vector3();
		return vectors;
	}
}

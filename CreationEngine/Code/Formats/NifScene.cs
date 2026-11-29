namespace CreationEngine.Formats;

/// <summary>
/// A drawable shape, in the model's NIF space.
/// </summary>
public sealed class NifShape
{
	public NifTransform Transform;
	public int ShaderProperty = -1;
	public int AlphaProperty = -1;

	public Vector3[] Positions = [];
	public Vector3[] Normals;
	public Vector3[] TangentsU; // direction of increasing U
	public Vector3[] TangentsV; // direction of increasing V
	public Vector2[] TexCoords;
	public Color32[] Colors;
	public int[] Indices = [];

	/// <summary>The bones that move each vertex, and how much. Null unless it was read with a skeleton.</summary>
	public (int Bone, float Weight)[][] Weights;

	/// <summary>The body part that each triangle belongs to, or -1. Null if none do.</summary>
	public int[] BodyParts;
}

/// <summary>
/// Walks a NIF's scene graph to gather its shapes and collision.
/// </summary>
public sealed class NifScene
{
	const uint FlagHidden = 1;
	const int MaxDepth = 64;

	static readonly HashSet<string> NodeTypes =
	[
		"NiNode", "BSFadeNode", "BSLeafAnimNode", "BSTreeNode", "BSMultiBoundNode", "BSOrderedNode", "BSValueNode",
		"BSBlastNode", "BSDamageStage", "BSDebrisNode", "BSRangeNode", "NiBillboardNode", "NiSwitchNode", "NiLODNode",
		"BSMasterParticleSystem", "BSFaceGenNiNode",
	];

	readonly NifFile file;
	readonly NifSkeleton skeleton;

	public List<NifShape> Shapes { get; } = [];
	public NifCollision Collision { get; }

	/// <param name="file">The file to read.</param>
	/// <param name="skeleton">What its shapes are attached to, or null to leave out those that are skinned.</param>
	public NifScene( NifFile file, NifSkeleton skeleton = null )
	{
		this.file = file;
		this.skeleton = skeleton;
		Collision = new NifCollision( file );
		foreach ( var root in file.Roots )
			Visit( root, NifTransform.Identity, -1, 0 );
	}

	/// <summary>
	/// Add each node but the root, along with what the node it's in was added as.
	/// </summary>
	internal static void VisitNodes( NifFile file, int index, int parent, Func<NifFile, string, NifTransform, int, int, int> add, int depth = 0 )
	{
		if ( depth > MaxDepth || !NodeTypes.Contains( file.TypeOf( index ) ?? "" ) )
			return;

		var reader = file.Open( index );
		var name = ReadObject( file, ref reader );
		reader.UInt32(); // flags
		var local = ReadTransform( ref reader );
		int collision = reader.Int32();
		if ( depth > 0 )
			parent = add( file, name, local, collision, parent );
		foreach ( var child in reader.Refs() )
			VisitNodes( file, child, parent, add, depth + 1 );
	}

	internal static string NameOf( NifFile file, int index )
	{
		if ( !file.IsBlock( index ) )
			return "";
		var reader = file.Open( index );
		return ReadObject( file, ref reader );
	}

	void Visit( int index, NifTransform parent, int bone, int depth )
	{
		var type = file.TypeOf( index );
		if ( type is null || depth > MaxDepth )
			return;

		bool isNode = NodeTypes.Contains( type );
		if ( !isNode && type is not ("BSTriShape" or "BSLODTriShape" or "BSMeshLODTriShape" or "BSSubIndexTriShape" or "NiTriShape" or "NiTriStrips")
			&& !(type == "BSDynamicTriShape" && skeleton is not null) )
			return;

		var reader = file.Open( index );
		var name = ReadObject( file, ref reader );
		uint flags = reader.UInt32();
		var local = ReadTransform( ref reader );
		int collision = reader.Int32();

		if ( (flags & FlagHidden) != 0 || name.StartsWith( "EditorMarker", StringComparison.OrdinalIgnoreCase ) )
			return;

		// Placing a model replaces its root's transform.
		var transform = depth == 0 ? parent : parent.Combine( local );
		if ( isNode && skeleton is not null && skeleton.IndexOf( name ) is >= 0 and var attached )
			(bone, transform) = (attached, skeleton.Bones[attached].World);
		Collision.Add( collision, transform );

		if ( !isNode )
		{
			var shape = type.StartsWith( "BS" ) ? ReadTriShape( ref reader, type == "BSDynamicTriShape" ) : ReadGeometry( ref reader );
			if ( shape is null || shape.Indices.Length == 0 )
				return;

			shape.Transform = shape.Weights is null ? transform : NifTransform.Identity;
			if ( skeleton is not null && shape.Weights is null )
			{
				// What doesn't belong to a bone would stay behind as the rest moves.
				if ( bone < 0 )
					return;
				shape.Weights = new (int, float)[shape.Positions.Length][];
				Array.Fill( shape.Weights, [(bone, 1)] );
			}
			Shapes.Add( shape );
			return;
		}

		var children = reader.Refs();
		if ( type is "NiSwitchNode" or "NiLODNode" )
		{
			reader.Refs(); // effects
			reader.UInt16(); // switch flags
			int active = reader.Int32();
			if ( type == "NiLODNode" ) active = 0; // most detailed first
			children = (uint)active < (uint)children.Length ? [children[active]] : [];
		}

		foreach ( var child in children )
			Visit( child, transform, bone, depth + 1 );
	}

	/// <summary>NiObjectNET</summary>
	static string ReadObject( NifFile file, ref NifReader reader )
	{
		var name = file.StringAt( reader.Int32() );
		reader.Refs(); // extra data
		reader.Int32(); // controller
		return name;
	}

	static NifTransform ReadTransform( ref NifReader reader )
	{
		var translation = reader.Vector3();
		var a = reader.Vector3();
		var b = reader.Vector3();
		var c = reader.Vector3();
		return NifTransform.FromRows( a, b, c, translation, reader.Single() );
	}

	[Flags]
	enum VertexFlags
	{
		Position = 1 << 0,
		TexCoord = 1 << 1,
		Normal = 1 << 3,
		Tangent = 1 << 4,
		Color = 1 << 5,
		Skin = 1 << 6,
	}

	NifShape ReadTriShape( ref NifReader reader, bool dynamic )
	{
		reader.Skip( 16 ); // bounding sphere
		int skinIndex = reader.Int32();
		var shape = new NifShape { ShaderProperty = reader.Int32(), AlphaProperty = reader.Int32() };

		ulong description = reader.UInt64();
		int triangles = reader.UInt16();
		int vertices = reader.UInt16();
		int size = reader.Int32();

		if ( skeleton is null || NifSkin.Read( file, skinIndex ) is not { VertexCount: > 0 } skin )
			return size > 0 ? ReadVertices( ref reader, shape, description, vertices, triangles ) : null;

		Vector3[] positions = null;
		reader.Skip( size );
		if ( dynamic )
		{
			reader.Int32(); // size of the particle data, which skinned shapes don't have
			positions = new Vector3[reader.Count( 1 ) / 16];
			for ( int i = 0; i < positions.Length; i++ )
				positions[i] = reader.Vector4();
		}

		var vertexReader = new NifReader( skin.Vertices );
		if ( ReadVertices( ref vertexReader, shape, skin.Description, skin.VertexCount, 0, positions ) is not { Weights: not null } )
			return null;

		var indices = new List<int>();
		var parts = new List<int>();
		foreach ( var (a, b, c, part) in skin.Triangles )
		{
			int before = indices.Count;
			AddTriangle( indices, skin.VertexCount, a, b, c );
			if ( indices.Count > before ) parts.Add( part );
		}
		shape.Indices = indices.ToArray();
		shape.BodyParts = parts.ToArray();
		Pose( shape, skin );
		return shape;
	}

	/// <summary>
	/// Move a skinned shape to where the skeleton's bones have it.
	/// </summary>
	void Pose( NifShape shape, NifSkin skin )
	{
		// Anything the skeleton doesn't have moves along with the head or the root.
		int fallback = Math.Max( skeleton.IndexOf( "NPC Head [Head]" ), 0 );
		var bones = new int[skin.Bones.Length];
		var transforms = new NifTransform[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			int bone = skeleton.IndexOf( skin.Bones[i] );
			bones[i] = bone < 0 ? fallback : bone;
			transforms[i] = bone < 0 ? NifTransform.Identity : skeleton.Bones[bone].World.Combine( skin.ToBone[i] );
		}

		for ( int i = 0; i < shape.Positions.Length; i++ )
		{
			Vector3 position = default, normal = default, u = default, v = default;
			float total = 0;
			foreach ( var (bone, weight) in shape.Weights[i] )
			{
				if ( bone >= bones.Length )
					throw new InvalidDataException( "NIF vertex has an invalid bone." );
				var transform = transforms[bone];
				position += transform.Apply( shape.Positions[i] ) * weight;
				if ( shape.Normals is not null )
					normal += transform.Rotate( shape.Normals[i] ) * weight;
				if ( shape.TangentsU is not null )
				{
					u += transform.Rotate( shape.TangentsU[i] ) * weight;
					v += transform.Rotate( shape.TangentsV[i] ) * weight;
				}
				total += weight;
			}

			if ( total <= 0 )
			{
				shape.Weights[i] = [(fallback, 1)];
				continue;
			}

			shape.Positions[i] = position / total;
			if ( shape.Normals is not null )
				shape.Normals[i] = normal.Normal;
			if ( shape.TangentsU is not null )
				(shape.TangentsU[i], shape.TangentsV[i]) = (u.Normal, v.Normal);
			shape.Weights[i] = shape.Weights[i].Select( x => (bones[x.Bone], x.Weight / total) ).ToArray();
		}
	}

	/// <param name="reader">Reads the vertices, and then the triangles.</param>
	/// <param name="shape">The shape they belong to.</param>
	/// <param name="description">What each vertex has.</param>
	/// <param name="vertices">How many vertices there are.</param>
	/// <param name="triangles">How many triangles there are.</param>
	/// <param name="positions">Where the vertices are, if they don't have that themselves.</param>
	static NifShape ReadVertices( ref NifReader reader, NifShape shape, ulong description, int vertices, int triangles, Vector3[] positions = null )
	{
		var flags = (VertexFlags)(description >> 44);
		bool hasPosition = positions is null;
		if ( hasPosition ? (flags & VertexFlags.Position) == 0 : positions.Length < vertices )
			return null;

		int stride = (int)(description & 15) * 4;
		int Offset( int attribute ) => (int)(description >> (attribute * 4) & 15) * 4;
		int texCoord = Offset( 2 ), normal = Offset( 4 ), tangent = Offset( 5 ), color = Offset( 6 ), skin = Offset( 7 );
		bool hasTexCoord = (flags & VertexFlags.TexCoord) != 0;
		bool hasNormal = (flags & VertexFlags.Normal) != 0;
		// Part of each tangent is stored with the position.
		bool hasTangent = hasPosition && hasNormal && (flags & VertexFlags.Tangent) != 0;
		bool hasColor = (flags & VertexFlags.Color) != 0;
		bool hasSkin = (flags & VertexFlags.Skin) != 0;

		shape.Positions = new Vector3[vertices];
		if ( hasTexCoord ) shape.TexCoords = new Vector2[vertices];
		if ( hasNormal ) shape.Normals = new Vector3[vertices];
		if ( hasTangent ) (shape.TangentsU, shape.TangentsV) = (new Vector3[vertices], new Vector3[vertices]);
		if ( hasColor ) shape.Colors = new Color32[vertices];
		if ( hasSkin ) shape.Weights = new (int, float)[vertices][];

		for ( int i = 0; i < vertices; i++ )
		{
			var vertex = reader.Bytes( stride );
			shape.Positions[i] = hasPosition ? new( Single( vertex, 0 ), Single( vertex, 4 ), Single( vertex, 8 ) ) : positions[i];
			if ( hasTexCoord )
				shape.TexCoords[i] = new( Half( vertex, texCoord ), Half( vertex, texCoord + 2 ) );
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
				var weights = new List<(int, float)>( NifSkin.Influences );
				for ( int j = 0; j < NifSkin.Influences; j++ )
				{
					if ( Half( vertex, skin + j * 2 ) is > 0 and var weight )
						weights.Add( (vertex[skin + NifSkin.Influences * 2 + j], weight) );
				}
				shape.Weights[i] = weights.ToArray();
			}
		}

		ReadTriangles( ref reader, shape, triangles );
		return shape;

		static float Signed( byte value ) => value / 255f * 2f - 1f;
		static float Single( ReadOnlySpan<byte> vertex, int offset ) => BitConverter.ToSingle( vertex[offset..] );
		static float Half( ReadOnlySpan<byte> vertex, int offset ) => (float)BitConverter.ToHalf( vertex[offset..] );
	}

	static void ReadTriangles( ref NifReader reader, NifShape shape, int triangles )
	{
		var indices = new List<int>( triangles * 3 );
		for ( int i = 0; i < triangles; i++ )
			AddTriangle( indices, shape.Positions.Length, reader.UInt16(), reader.UInt16(), reader.UInt16() );
		shape.Indices = indices.ToArray();
	}

	static void AddTriangle( List<int> indices, int vertices, int a, int b, int c )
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
	NifShape ReadGeometry( ref NifReader reader )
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

	internal static NifShape ReadGeometryData( NifFile file, int index )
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
				shape.TexCoords[i] = reader.Vector2();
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

	static Vector3[] Vectors( ref NifReader reader, int count )
	{
		var vectors = new Vector3[count];
		for ( int i = 0; i < count; i++ )
			vectors[i] = reader.Vector3();
		return vectors;
	}
}

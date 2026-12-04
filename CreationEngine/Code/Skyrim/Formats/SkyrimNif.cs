namespace CreationEngine.Formats;

/// <summary>
/// NIFs as written for Skyrim Special Edition. Their geometry, materials and collision are all inside them.
/// </summary>
public sealed class SkyrimNif : NifFormat
{
	const uint StreamVersion = 100;

	public override HashSet<string> GeometryTypes { get; } = ["BSTriShape", "BSLODTriShape", "BSMeshLODTriShape", "BSSubIndexTriShape", "NiTriShape", "NiTriStrips"];

	// Water and sky aren't static surfaces, and markers have no shader at all.
	public override HashSet<string> ShaderTypes { get; } = ["BSLightingShaderProperty", "BSEffectShaderProperty"];

	// Anything that deforms or moves geometry.
	public override HashSet<string> MovingTypes { get; } =
	[
		"NiSkinInstance", "BSDismemberSkinInstance", "BSDynamicTriShape", "NiGeomMorpherController",
		"NiControllerManager", "NiTransformController", "NiMultiTargetTransformController", "NiVisController",
		"NiPathController", "NiLookAtController", "BSLagBoneController", "BSProceduralLightningController",
		"BSBehaviorGraphExtraData", "bhkBlendCollisionObject",
	];

	public override HashSet<string> CollisionTypes { get; } = ["bhkCollisionObject"];

	public override HashSet<string> ParticleTypes { get; } = ["NiParticleSystem", "BSStripParticleSystem"];

	public override string FallbackBone => "NPC Head [Head]";

	public override bool Supports( uint streamVersion ) => streamVersion == StreamVersion;

	public override bool IsShape( string type, bool skinned ) => base.IsShape( type, skinned ) || skinned && type == "BSDynamicTriShape";

	public override NifShape ReadShape( NifFile file, string type, ref NifReader reader, NifSkeleton skeleton )
	{
		if ( type.StartsWith( "BS" ) )
			return ReadTriShape( file, ref reader, skeleton, type == "BSDynamicTriShape", type == "BSSubIndexTriShape" );

		var shape = NifGeometry.ReadGeometry( file, ref reader );
		if ( shape is not null )
			SetNormals( file, shape );
		return shape;
	}

	/// <summary>
	/// Give a shape the normals that its shader property needs, before it's moved to where its bones are.
	/// </summary>
	static void SetNormals( NifFile file, NifShape shape )
	{
		if ( SkyrimMaterial.HasModelSpaceNormals( file, shape.ShaderProperty ) )
			NifGeometry.UseModelSpace( shape );

		if ( shape.Eyes is { } eyes && SkyrimMaterial.ReadEyes( file, shape.ShaderProperty ) is var (left, right) )
			shape.ReflectionNormals = shape.Positions.Select( ( x, i ) => (x - Vector3.Lerp( left, right, eyes[i] )).Normal ).ToArray();
	}

	public override SurfaceMaterial ReadMaterial( NifFile file, NifShape shape ) => SkyrimMaterial.Read( file, shape );

	public override void ReadCollision( NifFile file, int index, NifTransform node, bool ragdoll, NifCollision collision )
	{
		if ( file.TypeOf( index ) == (ragdoll ? "bhkBlendCollisionObject" : "bhkCollisionObject") )
			new SkyrimCollision( file, collision ).AddBody( index, node, ragdoll );
	}

	public override NifChannel? ChannelOf( string type, int variable ) => type switch
	{
		"BSEffectShaderPropertyFloatController" => variable switch
		{
			0 => NifChannel.EmissiveMultiple,
			1 => NifChannel.FalloffStart,
			2 => NifChannel.FalloffStop,
			3 => NifChannel.FalloffStartOpacity,
			4 => NifChannel.FalloffStopOpacity,
			5 => NifChannel.Alpha,
			6 => NifChannel.OffsetU,
			7 => NifChannel.ScaleU,
			8 => NifChannel.OffsetV,
			9 => NifChannel.ScaleV,
			_ => null
		},
		"BSEffectShaderPropertyColorController" => variable == 0 ? NifChannel.EmissiveColor : null,
		"BSLightingShaderPropertyFloatController" => variable switch
		{
			0 => NifChannel.RefractionStrength,
			8 => NifChannel.EnvironmentScale,
			9 => NifChannel.Glossiness,
			10 => NifChannel.SpecularStrength,
			11 => NifChannel.EmissiveMultiple,
			12 => NifChannel.Alpha,
			20 => NifChannel.OffsetU,
			21 => NifChannel.ScaleU,
			22 => NifChannel.OffsetV,
			23 => NifChannel.ScaleV,
			_ => null
		},
		"BSLightingShaderPropertyColorController" => variable switch
		{
			0 => NifChannel.SpecularColor,
			1 => NifChannel.EmissiveColor,
			_ => null
		},
		"BSNiAlphaPropertyTestRefController" => NifChannel.AlphaThreshold,
		_ => null
	};

	const int TriangleSize = 3 * sizeof( ushort );

	/// <summary>
	/// What comes after the geometry of a BSSubIndexTriShape, or null if there's nothing.
	/// </summary>
	/// <param name="reader">Reads the geometry.</param>
	/// <param name="size">The size of the geometry.</param>
	static (int First, int Count)[] ReadSegments( NifReader reader, int size )
	{
		const int segmentSize = 9;
		reader.Skip( size );
		reader.Skip( reader.Int32() ); // particle data
		if ( reader.Remaining < sizeof( int ) )
			return null;

		var segments = new (int, int)[reader.Count( segmentSize )];
		for ( int i = 0; i < segments.Length; i++ )
		{
			reader.Byte(); // flags
			segments[i] = (reader.Int32() / 3, reader.Int32());
		}
		return segments;
	}

	static NifShape ReadTriShape( NifFile file, ref NifReader reader, NifSkeleton skeleton, bool dynamic, bool segmented )
	{
		reader.Skip( 16 ); // bounding sphere
		int skinIndex = reader.Int32();
		var shape = new NifShape { ShaderProperty = reader.Int32(), AlphaProperty = reader.Int32() };

		ulong description = reader.UInt64();
		int triangles = reader.UInt16();
		int vertices = reader.UInt16();
		int size = reader.Int32();

		if ( skeleton is null || SkyrimSkin.Read( file, skinIndex ) is not { VertexCount: > 0 } skin )
		{
			if ( size <= 0 )
				return null;
			int triangleData = reader.Position + size - triangles * TriangleSize;
			var segments = segmented ? ReadSegments( reader, size ) : null;
			if ( NifGeometry.ReadVertices( ref reader, shape, description, vertices, segments is null ? triangles : 0 ) is null )
				return null;
			if ( segments is not null && reader.Position == triangleData )
				NifGeometry.ReadTriangles( ref reader, shape, segments, triangles );
			SetNormals( file, shape );
			return shape;
		}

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
		if ( NifGeometry.ReadVertices( ref vertexReader, shape, skin.Description, skin.VertexCount, 0, positions ) is not { Weights: not null } )
			return null;

		var indices = new List<int>();
		var parts = new List<int>();
		foreach ( var (a, b, c, part) in skin.Triangles )
		{
			int before = indices.Count;
			NifGeometry.AddTriangle( indices, skin.VertexCount, a, b, c );
			if ( indices.Count > before ) parts.Add( part );
		}
		shape.Indices = indices.ToArray();
		shape.BodyParts = parts.ToArray();
		SetNormals( file, shape );
		skin.Pose( shape, skeleton, file.Format.FallbackBone );
		return shape;
	}
}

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

	public override string FallbackBone => "NPC Head [Head]";

	public override bool Supports( uint streamVersion ) => streamVersion == StreamVersion;

	public override bool IsShape( string type, bool skinned ) => base.IsShape( type, skinned ) || skinned && type == "BSDynamicTriShape";

	public override NifShape ReadShape( NifFile file, string type, ref NifReader reader, NifSkeleton skeleton ) =>
		type.StartsWith( "BS" ) ? ReadTriShape( file, ref reader, skeleton, type == "BSDynamicTriShape" ) : NifGeometry.ReadGeometry( file, ref reader );

	public override SurfaceMaterial ReadMaterial( NifFile file, NifShape shape ) => SkyrimMaterial.Read( file, shape );

	public override void ReadCollision( NifFile file, int index, NifTransform node, bool ragdoll, NifCollision collision )
	{
		if ( file.TypeOf( index ) == (ragdoll ? "bhkBlendCollisionObject" : "bhkCollisionObject") )
			new SkyrimCollision( file, collision ).AddBody( index, node );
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

	static NifShape ReadTriShape( NifFile file, ref NifReader reader, NifSkeleton skeleton, bool dynamic )
	{
		reader.Skip( 16 ); // bounding sphere
		int skinIndex = reader.Int32();
		var shape = new NifShape { ShaderProperty = reader.Int32(), AlphaProperty = reader.Int32() };

		ulong description = reader.UInt64();
		int triangles = reader.UInt16();
		int vertices = reader.UInt16();
		int size = reader.Int32();

		if ( skeleton is null || SkyrimSkin.Read( file, skinIndex ) is not { VertexCount: > 0 } skin )
			return size > 0 ? NifGeometry.ReadVertices( ref reader, shape, description, vertices, triangles ) : null;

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
		skin.Pose( shape, skeleton, file.Format.FallbackBone );
		return shape;
	}
}

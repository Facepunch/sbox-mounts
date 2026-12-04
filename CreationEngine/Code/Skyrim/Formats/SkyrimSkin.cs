namespace CreationEngine.Formats;

/// <summary>
/// How a shape's vertices are weighed between bones.
/// </summary>
public sealed class SkyrimSkin : NifSkin
{
	/// <summary>The shape's vertices, including those of every partition.</summary>
	public byte[] Vertices { get; private set; } = [];

	/// <summary>What each vertex has.</summary>
	public ulong Description { get; private set; }

	public int VertexCount { get; private set; }
	public List<(int A, int B, int C, int BodyPart)> Triangles { get; } = [];

	public static SkyrimSkin Read( NifFile file, int index )
	{
		var type = file.TypeOf( index );
		if ( type is not ("NiSkinInstance" or "BSDismemberSkinInstance") )
			return null;

		var reader = file.Open( index );
		int data = reader.Int32(), partitions = reader.Int32();
		reader.Int32(); // root
		var bones = reader.Refs();
		if ( file.TypeOf( data ) != "NiSkinData" || file.TypeOf( partitions ) != "NiSkinPartition" )
			return null;

		int[] bodyParts = [];
		if ( type == "BSDismemberSkinInstance" )
		{
			bodyParts = new int[reader.Count( 4 )];
			for ( int i = 0; i < bodyParts.Length; i++ )
			{
				reader.UInt16(); // flags
				bodyParts[i] = reader.UInt16();
			}
		}

		var skin = new SkyrimSkin { Bones = bones.Select( x => NifScene.NameOf( file, x ) ).ToArray() };
		skin.ReadData( file.Open( data ) );
		skin.ReadPartitions( file.Open( partitions ), bodyParts );
		return skin;
	}

	void ReadData( NifReader reader )
	{
		reader.Skip( 52 ); // the skeleton root's transform, which the bones' already account for
		int count = reader.Count( 70 );
		if ( count != Bones.Length )
			throw new InvalidDataException( "NIF skin has the wrong number of bones." );
		bool hasWeights = reader.Byte() != 0;
		ToBone = new NifTransform[count];
		for ( int i = 0; i < count; i++ )
		{
			var (a, b, c) = (reader.Vector3(), reader.Vector3(), reader.Vector3());
			var translation = reader.Vector3();
			ToBone[i] = NifTransform.FromRows( a, b, c, translation, reader.Single() );
			reader.Skip( 16 ); // bounding sphere
			int vertices = reader.UInt16();
			if ( hasWeights ) reader.Skip( vertices * 6 );
		}
	}

	void ReadPartitions( NifReader reader, int[] bodyParts )
	{
		int partitions = reader.Int32();
		int size = reader.Int32();
		int stride = reader.Int32();
		Description = reader.UInt64();
		Vertices = reader.Bytes( size ).ToArray();
		VertexCount = stride > 0 ? size / stride : 0;

		for ( int partition = 0; partition < partitions; partition++ )
		{
			int vertices = reader.UInt16(), triangles = reader.UInt16(), bones = reader.UInt16();
			int strips = reader.UInt16(), weights = reader.UInt16();
			reader.Skip( bones * 2 );
			if ( reader.Byte() != 0 ) reader.Skip( vertices * 2 );
			if ( reader.Byte() != 0 ) reader.Skip( vertices * weights * 4 );
			int indices = 0;
			for ( int i = 0; i < strips; i++ )
				indices += reader.UInt16();
			if ( reader.Byte() != 0 ) reader.Skip( (strips > 0 ? indices : triangles * 3) * 2 );
			if ( reader.Byte() != 0 ) reader.Skip( vertices * weights );
			reader.Skip( 10 ); // level of detail, and the vertex description again
			for ( int i = 0; i < triangles; i++ )
				Triangles.Add( (reader.UInt16(), reader.UInt16(), reader.UInt16(), partition < bodyParts.Length ? bodyParts[partition] : -1) );
		}
	}
}

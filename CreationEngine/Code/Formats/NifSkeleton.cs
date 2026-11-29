namespace CreationEngine.Formats;

/// <param name="Name">The name of its node.</param>
/// <param name="Parent">Index of the bone it's attached to, or -1.</param>
/// <param name="World">Where it is in the model, in NIF space.</param>
/// <param name="Capsules">The ragdoll's shapes, in the model's NIF space.</param>
/// <param name="Mass">The ragdoll body's mass.</param>
public sealed record NifBone( string Name, int Parent, NifTransform World, IReadOnlyList<NifCollision.Capsule> Capsules, float Mass );

/// <summary>
/// The bones that a skeleton NIF is made of. Parents come before their children.
/// </summary>
public sealed class NifSkeleton
{
	public List<NifBone> Bones { get; } = [];

	readonly Dictionary<string, int> indices = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The bone with this name, or -1.</summary>
	public int IndexOf( string name ) => indices.GetValueOrDefault( name ?? "", -1 );

	/// <summary>Half the size of what it takes up while it stands, in NIF space, or null if it doesn't say.</summary>
	public Vector3? Extents { get; }

	public NifSkeleton( NifFile file )
	{
		int bound = Enumerable.Range( 0, file.BlockCount ).FirstOrDefault( x => file.TypeOf( x ) == "BSBound", -1 );
		if ( bound >= 0 )
		{
			var reader = file.Open( bound );
			reader.Skip( 16 ); // name and center
			Extents = reader.Vector3();
		}

		foreach ( var root in file.Roots )
			NifScene.VisitNodes( file, root, -1, AddBone );
	}

	int AddBone( NifFile file, string name, NifTransform local, int collision, int parent )
	{
		if ( indices.ContainsKey( name ) )
			return parent;

		// Some nodes are scaled for what's attached to them, but bones can't be.
		var world = (parent < 0 ? local : Bones[parent].World.Combine( local )) with { Scale = 1 };
		var shapes = new NifCollision( file );
		shapes.AddBone( collision, world );
		indices[name] = Bones.Count;
		Bones.Add( new NifBone( name, parent, world, shapes.Capsules, shapes.Mass ) );
		return Bones.Count - 1;
	}
}

/// <summary>
/// How a shape's vertices are weighed between bones.
/// </summary>
public sealed class NifSkin
{
	public const int Influences = 4;

	/// <summary>The shape's vertices, including those of every partition.</summary>
	public byte[] Vertices { get; private set; } = [];

	/// <summary>What each vertex has.</summary>
	public ulong Description { get; private set; }

	public int VertexCount { get; private set; }
	public List<(int A, int B, int C, int BodyPart)> Triangles { get; } = [];

	/// <summary>Names of the nodes that the vertices' bone indices refer to.</summary>
	public string[] Bones { get; private set; } = [];

	/// <summary>From the shape's space to each bone's.</summary>
	public NifTransform[] ToBone { get; private set; } = [];

	public static NifSkin Read( NifFile file, int index )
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

		var skin = new NifSkin { Bones = bones.Select( x => NifScene.NameOf( file, x ) ).ToArray() };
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

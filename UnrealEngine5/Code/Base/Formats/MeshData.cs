namespace UnrealEngine5;

/// <summary>UE 5.1 cooked render data. Buffer slices refer to the package only while building the model.</summary>
internal sealed partial class MeshData
{
	public string[] Materials;
	public string Physics, Skeleton;
	public float Radius;
	public Bone[] Bones = [];
	public Lod[] Levels;
	public int Body, CollisionLod;
	public int[] Sockets = [];

	internal record struct Bone( string Name, int Parent, Transform Pose )
	{
		public BBox Bounds;
		public readonly Transform Bind => new( Pose.Position, Pose.Rotation );
	}
	internal sealed class Section
	{
		public int Material, FirstIndex, Triangles, FirstVertex, VertexCount;
		public bool Collision;
		public ushort[] Bones;
	}

	internal sealed class Lod
	{
		public Section[] Sections;
		public Dictionary<string, MorphDelta[]> Morphs;
		public ReadOnlyMemory<byte> Positions, Tangents, UVs, Colors, Indices, Weights;
		public float ScreenSize, SwitchDistance;
		public int IndexSize, Influences, Channels;
		public bool FloatUVs, PreciseTangents;

		public void ReadVertices( UnrealReader r )
		{
			if ( r.Int32() != 12 ) throw new InvalidDataException( "Invalid position stride." );
			int count = r.Count( 12 );
			Positions = r.Buffer( 12 );
			r.Take( 2 ); // Strip flags
			Channels = r.Int32();
			if ( r.Int32() != count || Channels is < 1 or > 8 ) throw new InvalidDataException( "Invalid vertex buffer." );
			FloatUVs = r.Int32() != 0;
			PreciseTangents = r.Int32() != 0;
			int tangentSize = PreciseTangents ? 16 : 8;
			int uvSize = FloatUVs ? 8 : 4;
			Tangents = r.Buffer( tangentSize );
			UVs = r.Buffer( uvSize );
			if ( Positions.Length / 12 != count || Tangents.Length / tangentSize != count || UVs.Length / uvSize != count * Channels )
				throw new InvalidDataException( "Inconsistent vertex count." );
		}

		public void ReadColors( UnrealReader r )
		{
			r.Take( 6 ); // Strip flags and stride
			if ( r.Int32() == 0 ) return;
			Colors = r.Buffer( 4 );
			if ( Colors.Length / 4 != Positions.Length / 12 ) throw new InvalidDataException( "Invalid color count." );
		}
	}

	public MeshData( PackageData package, bool skeletal )
	{
		var reader = package.Open( package.Root );
		if ( skeletal ) ReadSkeletal( package, reader );
		else ReadStatic( package, reader );

		// Unreal checks the coarsest level first. A finer level with the same or
		// smaller threshold is unreachable. Keep source indices intact for collision.
		float next = float.PositiveInfinity;
		for ( int i = Levels.Length - 1; i > 0; i-- )
		{
			var lod = Levels[i];
			if ( lod.ScreenSize <= 0 ) continue;
			// Projected sphere diameter at a 90 degree reference FOV.
			float distance = Radius / lod.ScreenSize;
			if ( !(distance > 0 && distance < next) ) continue;
			lod.SwitchDistance = next = distance;
		}
	}

	static void SkipSampler( UnrealReader r )
	{
		r.SkipArray( 4 ); // Probabilities
		r.SkipArray( 4 ); // Aliases
		r.Float(); // Total weight
	}

	static void BeginCooked( UnrealReader r )
	{
		if ( r.Int32() != 0 ) r.Take( 16 ); // Object GUID
		r.Take( 2 ); // Strip flags
	}

	static NotSupportedException Unsupported( int field ) => new( $"Unsupported mesh property {field}." );
}

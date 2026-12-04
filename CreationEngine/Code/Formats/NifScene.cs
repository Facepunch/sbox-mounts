namespace CreationEngine.Formats;

/// <summary>
/// A drawable shape, in the model's NIF space.
/// </summary>
public sealed class NifShape
{
	public string Name = "";
	public NifTransform Transform;
	public int ShaderProperty = -1;
	public int AlphaProperty = -1;

	public Vector3[] Positions = [];
	public Vector3[] Normals;
	public Vector3[] TangentsU; // direction of increasing U
	public Vector3[] TangentsV; // direction of increasing V
	public Vector2[] TexCoords;
	public Color32[] Colors;

	/// <summary>What it reflects by in place of its normals, if it's not those. Its vertex colors are made out of them then.</summary>
	public Vector3[] ReflectionNormals;

	/// <summary>Which eye each vertex is part of, from 0 for the left to 1 for the right. Null if there are none.</summary>
	public float[] Eyes;

	public int[] Indices = [];

	/// <summary>The segment that each triangle belongs to, such as a cell of what's seen from afar. Null if there are none.</summary>
	public int[] Segments;

	/// <summary>The bones that move each vertex, and how much. Null unless it was read with a skeleton.</summary>
	public (int Bone, float Weight)[][] Weights;

	/// <summary>The body part that each triangle belongs to, or -1. Null if none do.</summary>
	public int[] BodyParts;
}

/// <param name="Index">Its block.</param>
/// <param name="Name">What it's called.</param>
/// <param name="Local">Where it is in the node it's in.</param>
/// <param name="Collision">The block of its collision object, if it has one.</param>
readonly record struct NifNode( int Index, string Name, NifTransform Local, int Collision );

/// <summary>
/// Walks a NIF's scene graph to gather its shapes and collision.
/// </summary>
public sealed class NifScene
{
	const uint FlagHidden = 1;
	const int MaxDepth = 64;

	readonly NifFile file;
	readonly NifSkeleton skeleton;

	/// <summary>The file's own nodes, for what's skinned to those.</summary>
	readonly Lazy<NifSkeleton> nodes;

	readonly IReadOnlySet<int> excluded;

	public List<NifShape> Shapes { get; } = [];
	public NifCollision Collision { get; } = new();

	/// <param name="file">The file to read.</param>
	/// <param name="skeleton">What its shapes are attached to, or null to leave them where they are.</param>
	public NifScene( NifFile file, NifSkeleton skeleton = null )
	{
		this.file = file;
		this.skeleton = skeleton;
		if ( skeleton is null )
			nodes = new( () => new NifSkeleton( file ) );
		foreach ( var root in file.Roots )
			Visit( root, NifTransform.Identity, -1, 0 );
	}

	/// <summary>
	/// Only what's inside some nodes, whose own transforms are ignored.
	/// </summary>
	/// <param name="file">The file to read.</param>
	/// <param name="roots">The nodes.</param>
	/// <param name="excluded">Nodes to leave out, along with what's inside them, unless they're among those.</param>
	public NifScene( NifFile file, IEnumerable<int> roots, IReadOnlySet<int> excluded )
	{
		this.file = file;
		this.excluded = excluded;
		foreach ( var root in roots )
			Visit( root, NifTransform.Identity, -1, 0 );
	}

	/// <summary>
	/// Add each node but the root, along with what the node it's in was added as.
	/// </summary>
	internal static void VisitNodes( NifFile file, int index, int parent, Func<NifNode, int, int> add, int depth = 0 )
	{
		if ( depth > MaxDepth || !file.Format.NodeTypes.Contains( file.TypeOf( index ) ?? "" ) )
			return;

		var reader = file.Open( index );
		var name = ReadObject( file, ref reader );
		reader.UInt32(); // flags
		var local = ReadTransform( ref reader );
		int collision = reader.Int32();
		if ( depth > 0 )
			parent = add( new NifNode( index, name, local, collision ), parent );
		foreach ( var child in reader.Refs() )
			VisitNodes( file, child, parent, add, depth + 1 );
	}

	/// <summary>Whether what has a name is only for the editor.</summary>
	internal static bool IsMarker( string name ) => name.StartsWith( "EditorMarker", StringComparison.OrdinalIgnoreCase );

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
		if ( type is null || depth > MaxDepth || depth > 0 && excluded?.Contains( index ) == true )
			return;

		bool isNode = file.Format.NodeTypes.Contains( type );
		if ( !isNode && !file.Format.IsShape( type, skeleton is not null ) )
			return;

		var reader = file.Open( index );
		var name = ReadObject( file, ref reader );
		uint flags = reader.UInt32();
		var local = ReadTransform( ref reader );
		int collision = reader.Int32();

		if ( (flags & FlagHidden) != 0 || IsMarker( name ) )
			return;

		// Placing a model replaces its root's transform.
		var transform = depth == 0 ? parent : parent.Combine( local );
		if ( isNode && skeleton is not null && skeleton.IndexOf( name ) is >= 0 and var attached )
			(bone, transform) = (attached, skeleton.Bones[attached].World);
		file.Format.ReadCollision( file, collision, transform, false, Collision );

		if ( !isNode )
		{
			var shape = file.Format.ReadShape( file, type, ref reader, skeleton ?? nodes?.Value );
			if ( shape is null || shape.Indices.Length == 0 )
				return;

			shape.Name = name;
			shape.Transform = shape.Weights is null ? transform : NifTransform.Identity;
			if ( skeleton is null )
				shape.Weights = null;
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
}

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
		var shapes = new NifCollision();
		file.Format.ReadCollision( file, collision, world, true, shapes );
		indices[name] = Bones.Count;
		Bones.Add( new NifBone( name, parent, world, shapes.Capsules, shapes.Mass ) );
		return Bones.Count - 1;
	}
}

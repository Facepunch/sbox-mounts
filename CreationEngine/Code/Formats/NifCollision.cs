namespace CreationEngine.Formats;

/// <summary>
/// The Havok shapes of a NIF, in the model's NIF space.
/// </summary>
public sealed class NifCollision
{
	public record struct Sphere( Vector3 Center, float Radius, uint Material );
	public record struct Capsule( Vector3 A, Vector3 B, float Radius, uint Material );
	public record struct Hull( Vector3[] Points, uint Material );
	public record struct TriangleMesh( List<Vector3> Vertices, List<int> Indices, uint Material );

	public List<Sphere> Spheres { get; } = [];
	public List<Capsule> Capsules { get; } = [];
	public List<Hull> Hulls { get; } = [];
	public List<TriangleMesh> Meshes { get; } = [];

	/// <summary>Combined mass in kilograms, or zero if nothing was made to move.</summary>
	public float Mass { get; set; }

	public bool IsEmpty => Spheres.Count + Capsules.Count + Hulls.Count + Meshes.Count == 0;
}

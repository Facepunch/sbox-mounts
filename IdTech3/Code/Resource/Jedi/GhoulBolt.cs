namespace IdTech3.jedi;

/// <summary>Original GLM tag triangle, skinned with the final combined character pose.</summary>
public sealed class GhoulBolt
{
	private sealed record Influence( int Bone, Vector3 Local, float Weight );
	private readonly Influence[][] vertices;
	private readonly int longest, shortest;
	private GhoulBolt( Influence[][] points, int longSide, int shortSide )
	{
		vertices = points;
		longest = longSide;
		shortest = shortSide;
	}
	public static GhoulBolt Load( JediMount mount, string source, Model model, string name )
	{
		var mesh = GlmMesh.Parse( mount.ReadFile( source ) );
		var surface = mesh.Surfaces.FirstOrDefault( s => s.Name == name );
		if ( surface?.Vertices.Length != 3 )
			return null;
		var skeleton = mount.LoadSkeleton( mesh );
		var points = surface.Vertices.Select( v => v.Bones.Select( ( bone, i ) => new Influence(
			model.Bones.GetBone( skeleton.Bones[bone].Name ).Index,
			skeleton.Bones[bone].Bind.PointToLocal( v.Position ), v.Weights[i] ) ).ToArray() ).ToArray();
		var sides = Enumerable.Range( 0, 3 ).Select( i => (surface.Vertices[(i + 1) % 3].Position - surface.Vertices[i].Position).LengthSquared ).ToArray();
		return new GhoulBolt( points, Array.IndexOf( sides, sides.Max() ), Array.IndexOf( sides, sides.Min() ) );
	}
	public Transform Evaluate( Func<int, Transform> bonePose )
	{
		var p = vertices.Select( v => v.Aggregate( Vector3.Zero, ( sum, w ) => sum + bonePose( w.Bone ).PointToWorld( w.Local ) * w.Weight ) ).ToArray();
		var longAxis = (p[(longest + 1) % 3] - p[longest]).Normal;
		var shortAxis = (p[(shortest + 1) % 3] - p[shortest]).Normal;
		longAxis = (longAxis - shortAxis * longAxis.Dot( shortAxis )).Normal;
		var up = -Vector3.Cross( longAxis, shortAxis ).Normal;
		// tr_ghoul2.cpp G2_ProcessSurfaceBolt: columns = short, long, -cross; origin = vertex 2.
		// Mounted weapon vertices already include ModelRotation, so undo it at the attachment.
		return new Transform( p[2], Rotation.LookAt( shortAxis, up ) * GhoulCharacter.ModelRotation.Inverse );
	}
}

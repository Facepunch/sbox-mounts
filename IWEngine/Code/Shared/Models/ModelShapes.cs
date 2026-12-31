namespace IWEngine;

/// <summary>Bones and something to bump into.</summary>
static class ModelShapes
{
	/// <summary>s&amp;box wants the bind pose relative to the model, not the parent bone.</summary>
	public static void AddBones( ModelBuilder builder, BoneAt[] bones )
	{
		foreach ( var bone in bones ) builder.AddBone( bone.Name, bone.Place.Position, bone.Place.Rotation, bone.Parent < 0 ? null : bones[bone.Parent].Name );
	}

	/// <summary>In kilograms per cubic unit of the box around it, as most things are hollow.</summary>
	const float Density = 0.005f, Lightest = 2, Heaviest = 2000;
	const int HullRows = 5, HullColumns = 8;
	/// <summary>Points that are closer than this share of the size count as one.</summary>
	const float HullStep = 0.04f;

	/// <summary>The points that stick out the most. The engine drops hulls with too many of them, and what has no shape never falls.</summary>
	static List<Vector3> Outermost( List<Vector3> points )
	{
		var hull = new List<Vector3>();
		float step = BBox.FromPoints( points ).Size.Length * HullStep;
		for ( int row = 0; row < HullRows; row++ )
			for ( int column = 0; column < HullColumns; column++ )
			{
				var way = new Angles( 90f - row * 180f / (HullRows - 1), column * 360f / HullColumns, 0 ).ToRotation().Forward;
				var (best, most) = (Vector3.Zero, float.MinValue);
				foreach ( var point in points )
					if ( Vector3.Dot( point, way ) is var far && far > most ) (best, most) = (point, far);
				if ( points.Count > 0 && hull.All( x => x.Distance( best ) > step ) ) hull.Add( best );
			}
		return hull;
	}

	/// <summary>Give a model something to bump into and to be hit on.</summary>
	/// <param name="solid">Ragdolls have bodies of their own.</param>
	public static void AddShape( ModelBuilder builder, IEnumerable<MeshPiece> pieces, bool solid = true )
	{
		var (positions, triangles) = Join( pieces );
		if ( solid )
		{
			var hull = Outermost( positions );
			var size = BBox.FromPoints( positions ).Size;
			builder.WithMass( Math.Clamp( size.x * size.y * size.z * Density, Lightest, Heaviest ) );
			builder.AddCollisionHull( hull );
		}
		builder.AddTraceMesh( positions, triangles );
	}

	public static (List<Vector3> Positions, List<int> Triangles) Join( IEnumerable<MeshPiece> pieces )
	{
		var positions = new List<Vector3>();
		var triangles = new List<int>();
		foreach ( var piece in pieces )
		{
			int first = positions.Count;
			positions.AddRange( piece.Vertices.Select( x => x.Position ) );
			triangles.AddRange( piece.Indices.Select( x => first + x ) );
		}
		return (positions, triangles);
	}
}

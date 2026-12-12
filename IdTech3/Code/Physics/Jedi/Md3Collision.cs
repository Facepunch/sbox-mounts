namespace IdTech3.jedi;

public enum Md3CollisionMode
{
	ConvexHulls,
	TriangleMesh
}

/// <summary>Generated collision from frame-zero geometry; MD3 has no dedicated physics mesh.</summary>
public static class Md3Collision
{
	public sealed record Geometry( List<Vector3> Vertices, List<int> Indices, List<List<Vector3>> Hulls, int SkippedSurfaces, int DegenerateTriangles );
	internal sealed record Surface( string Shader, Vector3[] Positions, int[] Indices );

	internal static Geometry Prepare( IEnumerable<Surface> surfaces, Func<string, bool> isSolid )
	{
		var vertices = new List<Vector3>();
		var indices = new List<int>();
		var hulls = new List<List<Vector3>>();
		int skipped = 0, degenerate = 0;
		foreach ( var surface in surfaces )
		{
			if ( !isSolid( surface.Shader ) )
			{
				skipped++;
				continue;
			}

			var welded = new Dictionary<Vector3, int>();
			var points = new List<Vector3>();
			var triangles = new List<int>();
			int Index( Vector3 point )
			{
				if ( welded.TryGetValue( point, out var value ) )
					return value;
				value = points.Count;
				points.Add( point );
				welded.Add( point, value );
				return value;
			}

			for ( int i = 0; i < surface.Indices.Length; i += 3 )
			{
				var a = surface.Positions[surface.Indices[i]];
				var b = surface.Positions[surface.Indices[i + 1]];
				var c = surface.Positions[surface.Indices[i + 2]];
				if ( Vector3.Cross( b - a, c - a ).LengthSquared < 1e-10f )
				{
					degenerate++;
					continue;
				}

				triangles.Add( Index( a ) );
				triangles.Add( Index( b ) );
				triangles.Add( Index( c ) );
			}

			if ( triangles.Count == 0 )
				continue;
			int first = vertices.Count;
			vertices.AddRange( points );
			indices.AddRange( triangles.Select( x => first + x ) );
			// Keep one hull per render surface instead of filling all disconnected surfaces with a single hull.
			var origin = points[triangles[0]];
			var normal = Vector3.Cross( points[triangles[1]] - origin, points[triangles[2]] - origin ).Normal;
			if ( points.All( p => MathF.Abs( Vector3.Dot( p - origin, normal ) ) < 0.001f ) )
			{
				// Physics hulls need volume; a sheet receives 1/8 unit thickness on each side.
				hulls.Add( points.Select( p => p + normal * 0.125f ).Concat( points.Select( p => p - normal * 0.125f ) ).ToList() );
			}
			else
				hulls.Add( points );
		}

		return new Geometry( vertices, indices, hulls, skipped, degenerate );
	}

	internal static Geometry Add( ModelBuilder builder, IEnumerable<Surface> surfaces, Func<string, bool> isSolid, Md3CollisionMode mode )
	{
		return AddGeometry( builder, Prepare( surfaces, isSolid ), mode );
	}

	internal static void Add( ModelBuilder builder, Formats.ModelData model, JediMount mount )
	{
		var surfaces = model.Surfaces.Select( surface =>
		{
			var indices = surface.Indices.ToArray();
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
				(indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
			return new Surface( surface.Shader, surface.Vertices.Select( vertex => vertex.Position ).ToArray(), indices );
		} );
		AddGeometry( builder, Prepare( surfaces, mount.IsCollisionSolid ), mount.CollisionMode );
	}

	private static Geometry AddGeometry( ModelBuilder builder, Geometry geometry, Md3CollisionMode mode )
	{
		if ( mode == Md3CollisionMode.TriangleMesh )
		{
			if ( geometry.Indices.Count > 0 )
				builder.AddCollisionMesh( geometry.Vertices, geometry.Indices );
		}
		else
			foreach ( var hull in geometry.Hulls )
				builder.AddCollisionHull( hull );
		return geometry;
	}
}

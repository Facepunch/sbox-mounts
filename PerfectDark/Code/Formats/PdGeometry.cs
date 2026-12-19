using System;
using System.Collections.Generic;

namespace PerfectDark.Formats;

public static class PdGeometry
{
	/// <summary>
	/// The game's models carry baked colours, not normals, so normals are worked out from the
	/// triangles: each vertex gets the area-weighted average of every triangle that touches its
	/// position, across all the meshes given. Returns x,y,z per vertex for each mesh.
	/// </summary>
	public static float[][] Normals( IReadOnlyList<PdMesh> meshes )
	{
		var sums = new Dictionary<(float, float, float), (float X, float Y, float Z)>();

		foreach ( var mesh in meshes )
		{
			for ( int i = 0; i + 2 < mesh.Indices.Count; i += 3 )
			{
				var a = mesh.Vertices[mesh.Indices[i]];
				var b = mesh.Vertices[mesh.Indices[i + 1]];
				var c = mesh.Vertices[mesh.Indices[i + 2]];

				float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
				float vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
				float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;

				foreach ( var p in new[] { a, b, c } )
				{
					var key = (p.X, p.Y, p.Z);
					sums.TryGetValue( key, out var sum );
					sums[key] = (sum.X + nx, sum.Y + ny, sum.Z + nz);
				}
			}
		}

		var result = new float[meshes.Count][];
		for ( int m = 0; m < meshes.Count; m++ )
		{
			var vertices = meshes[m].Vertices;
			var normals = result[m] = new float[vertices.Count * 3];
			for ( int i = 0; i < vertices.Count; i++ )
			{
				sums.TryGetValue( (vertices[i].X, vertices[i].Y, vertices[i].Z), out var sum );
				float length = MathF.Sqrt( sum.X * sum.X + sum.Y * sum.Y + sum.Z * sum.Z );
				if ( length < 1e-6f ) (sum, length) = ((0, 1, 0), 1);
				normals[i * 3] = sum.X / length;
				normals[i * 3 + 1] = sum.Y / length;
				normals[i * 3 + 2] = sum.Z / length;
			}
		}

		return result;
	}
}

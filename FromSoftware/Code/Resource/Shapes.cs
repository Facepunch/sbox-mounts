using System;

namespace FromSoftware;

/// <summary>Simple shapes around the points of a model, for physics.</summary>
static class Shapes
{
	/// <summary>How many directions a hull reaches out to, as physics takes only so many points, and how thick it is at least.</summary>
	const int Directions = 40;
	const float Thinnest = 1;

	/// <summary>What a cubic meter weighs, in kilograms. Most things are hollow, or smaller than the boxes around their shapes.</summary>
	const float Density = 50, Lightest = 0.5f, Heaviest = 200;

	public static float Weight( IEnumerable<IReadOnlyCollection<Vector3>> hulls )
	{
		var volume = 0f;
		foreach ( var hull in hulls.Where( x => x.Count > 0 ) )
		{
			var size = BBox.FromPoints( hull ).Size / Space.Scale;
			volume += size.x * size.y * size.z;
		}

		return (volume * Density).Clamp( Lightest, Heaviest );
	}

	/// <summary>Points that are spread evenly around a ball.</summary>
	public static IEnumerable<Vector3> Ball => Enumerable.Range( 0, Directions ).Select( i =>
	{
		var height = 1 - (i + 0.5f) * 2 / Directions;
		var (sin, cos) = MathF.SinCos( i * MathF.PI * (3 - MathF.Sqrt( 5 )) );
		return new Vector3( new Vector2( cos, sin ) * MathF.Sqrt( 1 - height * height ), height );
	} );

	/// <summary>The outermost points in all directions.</summary>
	public static List<Vector3> Hull( IReadOnlyCollection<Vector3> points )
	{
		var found = Ball.Select( way => points.MaxBy( x => x.Dot( way ) ) ).ToHashSet();

		// Capes and blades are flat, and a hull must not be
		var size = BBox.FromPoints( found ).Size;
		if ( MathF.Min( size.x, MathF.Min( size.y, size.z ) ) >= Thinnest && found.Count > 3 ) return [.. found];
		return [.. found.SelectMany( x => new[] { x - Thinnest / 2, x + Thinnest / 2, x + new Vector3( Thinnest, -Thinnest, 0 ) / 2, x + new Vector3( 0, Thinnest, -Thinnest ) / 2 } )];
	}

	/// <summary>How far the triangles of a patch may lean away from its first one, as a cosine.</summary>
	const float Flatness = 0.9f;

	/// <summary>The corners of each part of a surface that hangs together and is nearly flat, such as a wall or a step.</summary>
	public static IEnumerable<HashSet<Vector3>> Patches( List<Vector3> vertices, List<int> indices )
	{
		var corners = new Dictionary<Vector3, List<int>>();
		for ( var i = 0; i + 2 < indices.Count; i += 3 )
			for ( var j = 0; j < 3; j++ )
			{
				var corner = vertices[indices[i + j]];
				if ( !corners.TryGetValue( corner, out var around ) ) corners[corner] = around = [];
				around.Add( i );
			}

		Vector3 Corner( int triangle, int index ) => vertices[indices[triangle + index]];
		Vector3 NormalOf( int triangle ) => (Corner( triangle, 1 ) - Corner( triangle, 0 )).Cross( Corner( triangle, 2 ) - Corner( triangle, 0 ) ).Normal;

		var taken = new HashSet<int>();
		for ( var first = 0; first + 2 < indices.Count; first += 3 )
		{
			if ( !taken.Add( first ) ) continue;
			var normal = NormalOf( first );
			var patch = new HashSet<Vector3>();
			var next = new Stack<int>( [first] );
			while ( next.TryPop( out var triangle ) )
				for ( var i = 0; i < 3; i++ )
				{
					patch.Add( Corner( triangle, i ) );
					foreach ( var other in corners[Corner( triangle, i )] )
						if ( MathF.Abs( NormalOf( other ).Dot( normal ) ) >= Flatness && taken.Add( other ) ) next.Push( other );
				}

			yield return patch;
		}
	}

	/// <summary>The bones that anything of a model follows, however little.</summary>
	public static HashSet<int> UsedBones( IEnumerable<ModelVertex[]> meshes )
	{
		var used = new HashSet<int>();
		foreach ( var vertex in meshes.SelectMany( x => x ) )
		{
			var (bones, weights) = (vertex.BlendIndices, vertex.BlendWeights);
			if ( weights.r > 0 ) used.Add( bones.r );
			if ( weights.g > 0 ) used.Add( bones.g );
			if ( weights.b > 0 ) used.Add( bones.b );
			if ( weights.a > 0 ) used.Add( bones.a );
		}

		return used;
	}

	/// <summary>What of a model follows each bone most, where it is at rest.</summary>
	public static List<Vector3>[] PointsOf( int count, IEnumerable<ModelVertex[]> meshes )
	{
		var points = new List<Vector3>[count];
		foreach ( var vertex in meshes.SelectMany( x => x ) )
		{
			var (bones, weights) = (vertex.BlendIndices, vertex.BlendWeights);
			var (bone, most) = (bones.r, weights.r);
			if ( weights.g > most ) (bone, most) = (bones.g, weights.g);
			if ( weights.b > most ) (bone, most) = (bones.b, weights.b);
			if ( weights.a > most ) (bone, most) = (bones.a, weights.a);
			if ( bone < points.Length ) (points[bone] ??= []).Add( vertex.Position );
		}

		return points;
	}
}

namespace IWEngine.ModernWarfare2;

/// <summary>
/// The game fades one ground into another by its corners. No shader of the engine can do that, but each material can have
/// a share of its own that's seen. So what fades is cut into strips, from hardly there to almost whole.
/// </summary>
sealed partial class ModelPiece
{
	/// <summary>How many strips there are from nothing to all of it.</summary>
	const int Strips = 8;
	const float Least = 1 / 255f;

	/// <summary>Which strip it is, or 0 for all that doesn't fade.</summary>
	public int Strip { get; private init; }

	/// <summary>How much of a strip is seen.</summary>
	public static float CoverOf( int strip ) => strip == 0 ? 1 : (strip - 0.5f) / Strips;

	readonly record struct Corner( ModelVertex Vertex, Vector2 Sheet, float Cover )
	{
		public static Corner Between( Corner a, Corner b, float cover )
		{
			float share = Math.Clamp( (cover - a.Cover) / (b.Cover - a.Cover), 0, 1 );
			var (p, q) = (a.Vertex, b.Vertex);
			return new( p with
			{
				Position = Vector3.Lerp( p.Position, q.Position, share ),
				Normal = Vector3.Lerp( p.Normal, q.Normal, share ).Normal,
				Tangent = Vector4.Lerp( p.Tangent, q.Tangent, share ),
				TexCoord = Vector2.Lerp( p.TexCoord, q.TexCoord, share )
			}, Vector2.Lerp( a.Sheet, b.Sheet, share ), cover );
		}
	}

	/// <summary>The same, cut up by how much of it is seen. What can't be seen is left out.</summary>
	public IEnumerable<ModelPiece> Faded()
	{
		var strips = new Dictionary<int, List<Corner>>();
		List<Corner> of( int strip ) => strips.TryGetValue( strip, out var list ) ? list : strips[strip] = [];
		Corner at( int index ) => new( Vertices[index], Sheet[index], Vertices[index].Color.a / 255f );
		for ( int i = 0; i + 2 < Indices.Length; i += 3 )
		{
			Corner[] all = [at( Indices[i] ), at( Indices[i + 1] ), at( Indices[i + 2] )];
			float low = all.Min( x => x.Cover ), high = all.Max( x => x.Cover );
			if ( high <= Least ) continue;
			if ( low >= 1 - Least )
			{
				of( 0 ).AddRange( all );
				continue;
			}
			int first = Math.Min( Strips - 1, (int)(low * Strips) ), last = Math.Min( Strips - 1, (int)MathF.Ceiling( high * Strips ) - 1 );
			if ( first >= last )
			{
				of( first + 1 ).AddRange( all );
				continue;
			}
			for ( int strip = first; strip <= last; strip++ )
			{
				var part = Cut( Cut( all, strip / (float)Strips, true ), (strip + 1) / (float)Strips, false );
				for ( int k = 2; k < part.Count; k++ ) of( strip + 1 ).AddRange( [part[0], part[k - 1], part[k]] );
			}
		}
		foreach ( var (strip, corners) in strips )
		{
			var vertices = corners.Select( x => x.Vertex with { Color = Color32.White } ).ToArray();
			yield return new() { Material = Material, Strip = strip, Vertices = vertices, Sheet = corners.Select( x => x.Sheet ).ToArray(), Indices = Enumerable.Range( 0, vertices.Length ).ToArray(), Bounds = BoundsOf( vertices ) };
		}
	}

	/// <summary>What's left of a shape on one side of where it is seen that much.</summary>
	static List<Corner> Cut( IReadOnlyList<Corner> shape, float cover, bool above )
	{
		var left = new List<Corner>( shape.Count + 1 );
		for ( int i = 0; i < shape.Count; i++ )
		{
			var (a, b) = (shape[i], shape[(i + 1) % shape.Count]);
			bool ina = above ? a.Cover >= cover : a.Cover <= cover, inb = above ? b.Cover >= cover : b.Cover <= cover;
			if ( ina ) left.Add( a );
			if ( ina != inb && a.Cover != b.Cover ) left.Add( Corner.Between( a, b, cover ) );
		}
		return left;
	}
}

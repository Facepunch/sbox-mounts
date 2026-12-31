using System;
using System.Runtime.CompilerServices;

namespace FromSoftware;

/// <summary>
/// Where a model has level water. The engine's water is made of rectangles, so the ragged shapes of the game's are covered with those.
/// They can reach a little under the banks, where the ground is above them.
/// </summary>
static class WaterAreas
{
	/// <summary>The size of the squares that rectangles are made of. Wide water has larger ones.</summary>
	const float Square = 64;

	const int MostSquares = 48, MostAreas = 8;

	/// <summary>In how many places along each of its sides a square is looked at.</summary>
	const int Samples = 3;

	/// <summary>How level water has to be, and how different in height it can be within a rectangle. Waterfalls are neither.</summary>
	const float Level = 0.98f, Rise = 3;

	static readonly ConditionalWeakTable<Model, BBox[]> known = new();

	/// <summary>The areas of a model as flat boxes at the height of the water, or nothing if it has none.</summary>
	public static BBox[] Of( Model model ) => known.TryGetValue( model, out var areas ) ? areas : [];

	public static void Remember( Model model, IEnumerable<(Vector3[] Points, int[] Indices)> water )
	{
		var areas = Find( [.. water.SelectMany( x => x.Indices.Chunk( 3 ).Where( y => y.Length == 3 ).Select( y => (x.Points[y[0]], x.Points[y[1]], x.Points[y[2]]) ) )] );
		if ( areas.Length > 0 ) known.AddOrUpdate( model, areas );
	}

	static BBox[] Find( (Vector3 A, Vector3 B, Vector3 C)[] triangles )
	{
		var level = triangles.Where( x => MathF.Abs( (x.B - x.A).Cross( x.C - x.A ).Normal.z ) > Level ).ToArray();
		if ( level.Length == 0 ) return [];

		var bounds = BBox.FromPoints( level.SelectMany( x => new[] { x.A, x.B, x.C } ) );
		var size = MathF.Max( Square, MathF.Max( bounds.Size.x, bounds.Size.y ) / MostSquares );
		int width = Math.Max( 1, (int)MathF.Ceiling( bounds.Size.x / size ) ), length = Math.Max( 1, (int)MathF.Ceiling( bounds.Size.y / size ) );

		// The height of the water in each square, if there is any
		var heights = new float?[width, length];
		foreach ( var (a, b, c) in level )
		{
			int firstX = Column( MathF.Min( a.x, MathF.Min( b.x, c.x ) ) - bounds.Mins.x, width ), lastX = Column( MathF.Max( a.x, MathF.Max( b.x, c.x ) ) - bounds.Mins.x, width );
			int firstY = Column( MathF.Min( a.y, MathF.Min( b.y, c.y ) ) - bounds.Mins.y, length ), lastY = Column( MathF.Max( a.y, MathF.Max( b.y, c.y ) ) - bounds.Mins.y, length );
			for ( var x = firstX; x <= lastX; x++ )
				for ( var y = firstY; y <= lastY; y++ )
					for ( var i = 0; i < Samples * Samples; i++ )
						if ( HeightAt( a, b, c, bounds.Mins.x + (x + (i % Samples + 0.5f) / Samples) * size, bounds.Mins.y + (y + (i / Samples + 0.5f) / Samples) * size ) is { } height )
							heights[x, y] = MathF.Max( height, heights[x, y] ?? height );
		}

		var areas = new List<(int Squares, BBox Box)>();
		for ( var y = 0; y < length; y++ )
			for ( var x = 0; x < width; x++ )
			{
				if ( heights[x, y] is not { } height ) continue;
				int right = x, top = y;
				while ( right + 1 < width && IsLevel( right + 1, right + 1, y, y ) ) right++;
				while ( top + 1 < length && IsLevel( x, right, top + 1, top + 1 ) ) top++;
				for ( var i = x; i <= right; i++ )
					for ( var j = y; j <= top; j++ ) heights[i, j] = null;

				var squares = (right - x + 1) * (top - y + 1);
				var corner = new Vector3( bounds.Mins.x + x * size, bounds.Mins.y + y * size, height );
				areas.Add( (squares, new BBox( corner, corner + new Vector3( (right - x + 1) * size, (top - y + 1) * size, 0 ) )) );

				bool IsLevel( int fromX, int toX, int fromY, int toY )
				{
					for ( var i = fromX; i <= toX; i++ )
						for ( var j = fromY; j <= toY; j++ )
							if ( heights[i, j] is not { } other || MathF.Abs( other - height ) > Rise ) return false;
					return true;
				}
			}

		return [.. areas.OrderByDescending( x => x.Squares ).Take( MostAreas ).Select( x => x.Box )];

		int Column( float place, int count ) => Math.Clamp( (int)(place / size), 0, count - 1 );
	}

	/// <summary>How high a triangle is at a place, or null if it is not there.</summary>
	static float? HeightAt( Vector3 a, Vector3 b, Vector3 c, float x, float y )
	{
		var whole = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
		if ( MathF.Abs( whole ) < 0.0001f ) return null;
		var first = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / whole;
		var second = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / whole;
		return first < 0 || second < 0 || first + second > 1 ? null : first * a.z + second * b.z + (1 - first - second) * c.z;
	}
}

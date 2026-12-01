namespace CreationEngine.Formats;

/// <summary>
/// How thick something long is around where it's held, which is at its origin. It's along the Y axis.
/// </summary>
public sealed class SkyrimShaft
{
	/// <summary>How far along it is known from where it's held, and in how many slices and directions.</summary>
	public const float Reach = 12;
	const int Slices = 25, Directions = 32;

	/// <summary>How far along the middle is that of.</summary>
	const float MiddleReach = 5;

	readonly float[,] radii = new float[Slices, Directions];

	/// <summary>The middle of it, across the Y axis.</summary>
	public Vector3 Middle { get; }

	/// <param name="shapes">What it looks like.</param>
	public SkyrimShaft( IEnumerable<NifShape> shapes )
	{
		var slices = Enumerable.Range( 0, Slices ).Select( _ => new List<(Vector2 A, Vector2 B)>() ).ToArray();
		foreach ( var shape in shapes )
		{
			var points = shape.Positions.Select( shape.Transform.Apply ).ToArray();
			for ( int i = 0; i + 2 < shape.Indices.Length; i += 3 )
			{
				Vector3 a = points[shape.Indices[i]], b = points[shape.Indices[i + 1]], c = points[shape.Indices[i + 2]];
				for ( int slice = 0; slice < Slices; slice++ )
				{
					if ( Cross( a, b, c, HeightOf( slice ) ) is { } segment )
						slices[slice].Add( segment );
				}
			}
		}

		Vector2 low = float.MaxValue, high = float.MinValue;
		for ( int slice = 0; slice < Slices; slice++ )
		{
			if ( MathF.Abs( HeightOf( slice ) ) > MiddleReach )
				continue;
			foreach ( var (a, b) in slices[slice] )
			{
				low = Vector2.Min( low, Vector2.Min( a, b ) );
				high = Vector2.Max( high, Vector2.Max( a, b ) );
			}
		}
		if ( low.x > high.x )
			throw new InvalidDataException( "There's nothing to hold." );

		var middle = (low + high) / 2;
		Middle = new Vector3( middle.x, 0, middle.y );
		for ( int slice = 0; slice < Slices; slice++ )
		{
			for ( int direction = 0; direction < Directions; direction++ )
			{
				float angle = MathF.Tau * direction / Directions;
				var ray = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
				foreach ( var (a, b) in slices[slice] )
					radii[slice, direction] = MathF.Max( radii[slice, direction], DistanceAlong( ray, a - middle, b - middle ) );
			}
		}
	}

	static float HeightOf( int slice ) => Reach * (2f * slice / (Slices - 1) - 1);

	/// <summary>Where a triangle is cut at some height, or null if it isn't.</summary>
	static (Vector2, Vector2)? Cross( Vector3 a, Vector3 b, Vector3 c, float height )
	{
		Vector2? first = null;
		foreach ( var (from, to) in ((Vector3, Vector3)[])[(a, b), (b, c), (c, a)] )
		{
			if ( from.y < height == to.y < height )
				continue;
			var at = Vector3.Lerp( from, to, (height - from.y) / (to.y - from.y) );
			var point = new Vector2( at.x, at.z );
			if ( first is { } other )
				return (other, point);
			first = point;
		}
		return null;
	}

	/// <summary>How far along a ray from the origin a line is, or zero if the ray misses it.</summary>
	static float DistanceAlong( Vector2 ray, Vector2 a, Vector2 b )
	{
		float sideA = ray.x * a.y - ray.y * a.x, sideB = ray.x * b.y - ray.y * b.x;
		if ( sideA < 0 == sideB < 0 )
			return 0;
		return Vector2.Dot( Vector2.Lerp( a, b, sideA / (sideA - sideB) ), ray );
	}

	/// <summary>How far away from its surface a point is, which is negative inside of it.</summary>
	public float Distance( Vector3 point )
	{
		var offset = point - Middle;
		float slice = Math.Clamp( (offset.y / Reach + 1) / 2 * (Slices - 1), 0, Slices - 1.001f );
		float direction = MathF.Atan2( offset.z, offset.x ) / MathF.Tau * Directions;
		if ( direction < 0 ) direction += Directions;
		int below = (int)slice, left = (int)direction % Directions, right = (left + 1) % Directions;
		float Radius( int s ) => MathX.Lerp( radii[s, left], radii[s, right], direction - MathF.Floor( direction ) );
		return MathF.Sqrt( offset.x * offset.x + offset.z * offset.z ) - MathX.Lerp( Radius( below ), Radius( below + 1 ), slice - below );
	}
}

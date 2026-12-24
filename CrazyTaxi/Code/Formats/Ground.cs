namespace CrazyTaxi.Formats;

/// <summary>A stage's ground, to look up what's under a place (FUN_0050C6D0). In the game's units.</summary>
sealed class Ground
{
	readonly Dictionary<(int, int), List<(Vector3[] Corners, int Surface)>> _cells = new();

	/// <param name="challenge">In Crazy Box, whose: each has its own. -1 for a city.</param>
	public Ground( GameExe exe, ReadOnlySpan<byte> col, int challenge = -1 )
	{
		var floor = challenge < 0 ? default : exe.ChallengeCollision( challenge ).Floor;
		foreach ( var polygon in challenge < 0 ? ColDC.ReadGround( col ) : ColDC.ReadGround( col, floor.Table, floor.Cells ) )
		{
			var (min, max) = (Cell( polygon.Corners.Min( c => c.x ), polygon.Corners.Min( c => c.z ) ), Cell( polygon.Corners.Max( c => c.x ), polygon.Corners.Max( c => c.z ) ));
			for ( int x = min.X; x <= max.X; x++ )
				for ( int z = min.Z; z <= max.Z; z++ )
				{
					if ( !_cells.TryGetValue( (x, z), out var cell ) ) _cells[(x, z)] = cell = new();
					cell.Add( polygon );
				}
		}
	}

	static (int X, int Z) Cell( float x, float z ) => ((int)MathF.Floor( x / 256 ), (int)MathF.Floor( z / 256 ));

	/// <summary>The highest ground under a place, from a little above it: how high, what it's made of (-1 for none), and its way up.</summary>
	public (float Height, int Surface, Vector3 Up) Under( Vector3 p, float above = 16.5f )
	{
		(float, int, Vector3) best = (float.MinValue, -1, Vector3.Up);
		if ( !_cells.TryGetValue( Cell( p.x, p.z ), out var cell ) ) return best;
		foreach ( var (c, surface) in cell )
			for ( int k = 1; k + 1 < c.Length; k++ )
			{
				Vector3 a = c[0], e = c[k] - a, f = c[k + 1] - a;
				float d = e.x * f.z - f.x * e.z;
				if ( MathF.Abs( d ) < 1e-4f ) continue;
				float u = ((p.x - a.x) * f.z - f.x * (p.z - a.z)) / d, v = (e.x * (p.z - a.z) - (p.x - a.x) * e.z) / d;
				if ( u < 0 || v < 0 || u + v > 1 ) continue;
				float y = a.y + e.y * u + f.y * v;
				if ( y > p.y + above || y <= best.Item1 ) continue;
				var up = Vector3.Cross( e, f ).Normal;
				best = (y, surface, up.y < 0 ? -up : up);
			}
		return best;
	}
}

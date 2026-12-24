using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>
/// A stage's collision as the game has it (colDC, see <see cref="ColDC"/>), instead of its drawn geometry: the 3D
/// polygons the taxi stands on, the 2D layer's walls as vertical strips, and its circles (posts) as 12-sided prisms.
/// Each of Crazy Box's challenges has grids of its own for both layers, and only what they point at.
/// </summary>
sealed class CollisionLoader( int stage, int challenge ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var data = Host.ColFile( stage );
		var points = new List<Vector3>();
		var indices = new List<int>();

		var (polygons, grid) = challenge < 0 ? (ColDC.ReadPolygons( data ), Host.Exe.Collision2D( stage )) : Challenge( data );
		foreach ( var poly in polygons )
		{
			int start = points.Count;
			foreach ( var p in poly ) points.Add( Conv.Position( p ) );
			// Stored against the normal like the models' triangles: two corners swapped for the engine's way round
			for ( int k = 1; k + 1 < poly.Length; k++ ) { indices.Add( start ); indices.Add( start + k + 1 ); indices.Add( start + k ); }
		}

		var builder = Model.Builder.WithName( Path );
		var (walls, circles) = ColDC.Read2D( data, grid.Table, grid.Cells );
		foreach ( var w in walls )
		{
			var along = new Vector2( -w.Normal.y, w.Normal.x );
			var end = w.Start + along * w.Length;
			int s = points.Count;
			points.Add( Conv.Position( new Vector3( w.Start.x, w.MinY, w.Start.y ) ) );
			points.Add( Conv.Position( new Vector3( end.x, w.MinY, end.y ) ) );
			points.Add( Conv.Position( new Vector3( end.x, w.MaxY, end.y ) ) );
			points.Add( Conv.Position( new Vector3( w.Start.x, w.MaxY, w.Start.y ) ) );
			// Both faces: the game's walls push one way, but nothing here should pass through one either
			indices.AddRange( new[] { s, s + 1, s + 2, s, s + 2, s + 3, s, s + 2, s + 1, s, s + 3, s + 2 } );
		}
		builder.AddCollisionMesh( points, indices );

		foreach ( var c in circles )
		{
			var hull = new List<Vector3>();
			for ( int k = 0; k < 12; k++ )
			{
				float a = k * MathF.PI * 2 / 12;
				var at = c.Center + new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * c.Radius;
				hull.Add( Conv.Position( new Vector3( at.x, c.MinY, at.y ) ) );
				hull.Add( Conv.Position( new Vector3( at.x, c.MaxY, at.y ) ) );
			}
			builder.AddCollisionHull( hull );
		}
		return builder.Create();
	}

	(List<Vector3[]> Polygons, (uint Table, int Cells) Grid) Challenge( byte[] data )
	{
		var (floor, walls) = Host.Exe.ChallengeCollision( challenge );
		return (ColDC.ReadPolygons( data, floor.Table, floor.Cells ), walls);
	}
}

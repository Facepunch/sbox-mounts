using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A place on a map where something happens, as its makers cut it out.</summary>
sealed class Volume
{
	/// <summary>How far a corner may stick out of a side that still counts as flat.</summary>
	const float Flat = 0.1f;

	readonly Plane[][] _blocks;
	public BBox Bounds { get; }

	public Volume( ZoneBrush[] blocks, Transform at )
	{
		var corners = blocks.Select( x => Enumerable.Range( 0, x.Corners.Length / 3 ).Select( i => at.PointToWorld( new Vector3( x.Corners[i * 3], x.Corners[i * 3 + 1], x.Corners[i * 3 + 2] ) ) ).ToArray() ).Where( x => x.Length > 3 ).ToArray();
		Bounds = BBox.FromPoints( corners.SelectMany( x => x ) );
		_blocks = corners.Select( SidesOf ).ToArray();
	}

	/// <summary>The sides of what's between some corners: all planes through three of them that have the rest behind them.</summary>
	static Plane[] SidesOf( Vector3[] corners )
	{
		var sides = new List<Plane>();
		for ( int a = 0; a < corners.Length; a++ )
			for ( int b = a + 1; b < corners.Length; b++ )
				for ( int c = b + 1; c < corners.Length; c++ )
				{
					var normal = Vector3.Cross( corners[b] - corners[a], corners[c] - corners[a] );
					if ( normal.LengthSquared < 0.01f ) continue;
					normal = normal.Normal;
					float at = Vector3.Dot( normal, corners[a] );
					bool front = false, back = false;
					foreach ( var corner in corners )
					{
						float away = Vector3.Dot( normal, corner ) - at;
						front |= away > Flat;
						back |= away < -Flat;
					}
					if ( front && back || !front && !back ) continue;
					var side = front ? new Plane( -normal, -at ) : new Plane( normal, at );
					if ( !sides.Any( x => x.Normal.Dot( side.Normal ) > 0.9999f ) ) sides.Add( side );
				}
		return sides.ToArray();
	}

	/// <param name="room">How far outside still counts.</param>
	public bool Contains( Vector3 at, float room = 0 ) => Bounds.Grow( room ).Contains( at ) && _blocks.Any( x => x.All( side => Vector3.Dot( side.Normal, at ) - side.Distance <= room ) );
}

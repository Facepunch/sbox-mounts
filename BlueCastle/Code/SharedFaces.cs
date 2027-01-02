using System;
using System.Collections.Generic;

namespace BlueCastle;

// The title arena and poker room reuse faces from the surrounding
// buildings, partitioned differently. Compare in world space, allowing
// for quantisation and either winding. Keep the smaller set's material.
internal sealed class SharedFaces
{
	const float Epsilon = 0.04f;
	readonly Dictionary<(int, int, int), int> cells = new();
	readonly List<(Vector3 A, Vector3 B, Vector3 C, int Next)> triangles = new();
	static int Bin( float value ) => (int)MathF.Floor( value );

	internal void Add( Vector3 a, Vector3 b, Vector3 c )
	{
		var p = (a + b + c) / 3;
		var key = (Bin( p.x ), Bin( p.y ), Bin( p.z ));
		int previous = cells.GetValueOrDefault( key, -1 );
		cells[key] = triangles.Count;
		triangles.Add( (a, b, c, previous) );
	}

	static bool Close( Vector3 a, Vector3 b ) =>
		MathF.Abs( a.x - b.x ) <= Epsilon && MathF.Abs( a.y - b.y ) <= Epsilon && MathF.Abs( a.z - b.z ) <= Epsilon;

	internal bool Contains( Vector3 a, Vector3 b, Vector3 c )
	{
		bool Pair( Vector3 s, Vector3 t ) => (Close( s, b ) && Close( t, c )) || (Close( s, c ) && Close( t, b ));
		var p = (a + b + c) / 3;
		for ( int x = Bin( p.x - Epsilon ); x <= Bin( p.x + Epsilon ); x++ )
			for ( int y = Bin( p.y - Epsilon ); y <= Bin( p.y + Epsilon ); y++ )
				for ( int z = Bin( p.z - Epsilon ); z <= Bin( p.z + Epsilon ); z++ )
				{
					if ( !cells.TryGetValue( (x, y, z), out int i ) ) continue;
					while ( i >= 0 )
					{
						var f = triangles[i];
						if ( (Close( f.A, a ) && Pair( f.B, f.C )) || (Close( f.B, a ) && Pair( f.A, f.C )) ||
							(Close( f.C, a ) && Pair( f.A, f.B )) ) return true;
						i = f.Next;
					}
				}
		return false;
	}
}

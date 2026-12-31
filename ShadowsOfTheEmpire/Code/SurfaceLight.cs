using Sandbox;
using System;
using System.Collections.Generic;
using Part = ShadowsOfTheEmpire.LevelData.Part;
using Point = ShadowsOfTheEmpire.LevelData.SurfacePoint;

namespace ShadowsOfTheEmpire;

// Sandbox adaptation. Source RGB modulates the PC texture in gamma space.
// Sample that modulation alone, never the texture, fog, sky or effects.
internal sealed class SurfaceLight
{
	const int Limit = 16384;
	float spacing;
	readonly Dictionary<(int, int, int), float> cells = new();
	internal float Average { get; private set; }
	internal int Count => cells.Count;

	internal float Sample( Vector3 position )
	{
		var p = position / spacing - new Vector3( 0.5f );
		int x = (int)MathF.Floor( p.x ), y = (int)MathF.Floor( p.y ), z = (int)MathF.Floor( p.z );
		float u = p.x - x, v = p.y - y, w = p.z - z;
		float value = 0;
		for ( int i = 0; i < 8; i++ )
		{
			int a = i & 1, b = (i >> 1) & 1, c = i >> 2;
			float weight = (a == 0 ? 1-u : u) * (b == 0 ? 1-v : v) * (c == 0 ? 1-w : w);
			value += weight * (cells.TryGetValue( (x+a, y+b, z+c), out var light ) ? light : Average);
		}
		return value;
	}

	// Exists only while decoding the map. Weight by area so tessellation
	// density doesn't decide which surface lights a room.
	internal sealed class Builder( LevelData level, float units )
	{
		Dictionary<(int, int, int), (double Sum, double Area)> bins = new();
		float spacing = 96f;

		// Doubling aligned cell widths keeps every old cell inside its new
		// parent. Large outdoor courses cannot grow the table unboundedly.
		void Coarsen()
		{
			var next = new Dictionary<(int, int, int), (double Sum, double Area)>( Limit );
			foreach ( var ((x,y,z), value) in bins )
			{
				var key = (x >> 1, y >> 1, z >> 1);
				next.TryGetValue( key, out var old );
				next[key] = (old.Sum + value.Sum, old.Area + value.Area);
			}
			bins = next;
			spacing *= 2;
		}
		double total, area;
		LevelData.Basis matrix;

		internal void Add( IEnumerable<Part> parts )
		{
			LevelData.Polygon visit = Polygon;
			foreach ( var part in parts )
			{
				if ( level.Picture( part.Record ) < 0 ) continue;
				matrix = part.Matrix;
				level.ReadPolygons( part.Record, visit );
			}
		}

		static float Light( Point p ) => (p.Color.r + p.Color.g + p.Color.b) / 765f;
		Vector3 World( Point p ) => matrix.Apply( p.Position ) * units;

		void Polygon( Point a, Point b, Point c, Point d, int count, int parameter )
		{
			Triangle( World( a ), World( b ), World( c ), Light( a ), Light( b ), Light( c ) );
			if ( count == 4 ) Triangle( World( a ), World( c ), World( d ), Light( a ), Light( c ), Light( d ) );
		}

		void Triangle( Vector3 a, Vector3 b, Vector3 c, float la, float lb, float lc )
		{
			var ab = b-a;
			var ac = c-a;
			float size = Vector3.Cross( ab, ac ).Length;
			if ( !(size > 0) || !float.IsFinite( size ) ) return;
			area += size;
			total += size * (la + lb + lc) / 3;
			// Uniform subtriangle centroids. Bound work even for distant scenery.
			int n = Math.Clamp( (int)MathF.Ceiling( MathF.Max( ab.Length, MathF.Max( ac.Length, (c-b).Length ) ) / spacing ), 1, 16 );
			float weight = size / (n*n);
			for ( int i = 0; i < n; i++ )
				for ( int j = 0; j < n-i; j++ )
					for ( int k = 1; k <= (i+j+1 < n ? 2 : 1); k++ )
					{
						float u = (i + k/3f) / n, v = (j + k/3f) / n;
						var p = (a + ab*u + ac*v) / spacing;
						float brightness = la + (lb-la)*u + (lc-la)*v;
						var key = ((int)MathF.Floor( p.x ), (int)MathF.Floor( p.y ), (int)MathF.Floor( p.z ));
						bins.TryGetValue( key, out var old );
						bins[key] = (old.Sum + brightness*weight, old.Area + weight);
						while ( bins.Count > Limit ) Coarsen();
					}
		}

		internal SurfaceLight Finish()
		{
			var result = new SurfaceLight { spacing = spacing, Average = area > 0 ? (float)(total / area) : 1 };
			result.cells.EnsureCapacity( bins.Count );
			foreach ( var (key, value) in bins ) result.cells.Add( key, (float)(value.Sum / value.Area) );
			return result;
		}
	}
}

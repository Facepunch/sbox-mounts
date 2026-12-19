using System;
using System.Collections.Generic;

namespace PerfectDark.Formats;

/// <summary>
/// Finds somewhere to stand in a level: a piece of floor near the middle with nothing low overhead.
/// The game's own start positions come from mission scripts, which the mount does not run.
/// </summary>
public static class PdSpawn
{
	const int MostTried = 400;

	/// <summary>
	/// Triangles are nine numbers each, corners in the order that faces the viewer anticlockwise.
	/// <paramref name="up"/> says which of a corner's three numbers is height.
	/// </summary>
	public static bool Find( float[] triangles, int up, float headroom, out float[] at )
	{
		at = null;
		int a = (up + 1) % 3, b = (up + 2) % 3;   // the two level axes, in the order that keeps "up" positive
		int count = triangles.Length / 9;

		var floors = new List<int>();
		var along = new List<float>();
		var across = new List<float>();
		for ( int t = 0; t < count; t++ )
		{
			int o = t * 9;
			float e1a = triangles[o + 3 + a] - triangles[o + a], e1b = triangles[o + 3 + b] - triangles[o + b], e1u = triangles[o + 3 + up] - triangles[o + up];
			float e2a = triangles[o + 6 + a] - triangles[o + a], e2b = triangles[o + 6 + b] - triangles[o + b], e2u = triangles[o + 6 + up] - triangles[o + up];
			float nu = e1a * e2b - e1b * e2a, na = e1b * e2u - e1u * e2b, nb = e1u * e2a - e1a * e2u;
			float length = MathF.Sqrt( nu * nu + na * na + nb * nb );
			if ( length <= 0 || nu < length * 0.9f ) continue;        // not close to level, or facing down
			if ( length < headroom * headroom / 8 ) continue;         // too small to stand on

			floors.Add( t );
			along.Add( (triangles[o + a] + triangles[o + 3 + a] + triangles[o + 6 + a]) / 3 );
			across.Add( (triangles[o + b] + triangles[o + 3 + b] + triangles[o + 6 + b]) / 3 );
		}
		if ( floors.Count == 0 ) return false;

		float middleA = Median( along ), middleB = Median( across );
		var order = new int[floors.Count];
		var distance = new float[floors.Count];
		for ( int i = 0; i < order.Length; i++ )
		{
			order[i] = i;
			float da = along[i] - middleA, db = across[i] - middleB;
			distance[i] = da * da + db * db;
		}
		Array.Sort( distance, order );

		for ( int n = 0; n < order.Length && n < MostTried; n++ )
		{
			int i = order[n], o = floors[i] * 9;
			float pa = along[i], pb = across[i];
			float height = (triangles[o + up] + triangles[o + 3 + up] + triangles[o + 6 + up]) / 3;
			if ( Covered( triangles, count, a, b, up, pa, pb, height + 1, height + headroom ) ) continue;

			at = new float[3];
			at[a] = pa;
			at[b] = pb;
			at[up] = height;
			return true;
		}
		return false;
	}

	static float Median( List<float> values )
	{
		var sorted = values.ToArray();
		Array.Sort( sorted );
		return sorted[sorted.Length / 2];
	}

	/// <summary>Is there any surface directly over the point between the two heights?</summary>
	static bool Covered( float[] tri, int count, int a, int b, int up, float pa, float pb, float low, float high )
	{
		for ( int t = 0; t < count; t++ )
		{
			int o = t * 9;
			float ax = tri[o + a], ay = tri[o + b], bx = tri[o + 3 + a], by = tri[o + 3 + b], cx = tri[o + 6 + a], cy = tri[o + 6 + b];
			float d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
			if ( MathF.Abs( d ) < 1e-6f ) continue;
			float u = ((by - cy) * (pa - cx) + (cx - bx) * (pb - cy)) / d;
			float v = ((cy - ay) * (pa - cx) + (ax - cx) * (pb - cy)) / d;
			if ( u < 0 || v < 0 || u + v > 1 ) continue;
			float h = u * tri[o + up] + v * tri[o + 3 + up] + (1 - u - v) * tri[o + 6 + up];
			if ( h > low && h < high ) return true;
		}
		return false;
	}
}

using System;

namespace Quake;

internal static class LiquidHulls
{
	// Each wet leaf is the intersection of its ancestor half-spaces.
	internal static void Build( LiquidMap.Node[] nodes, int root, BBox world, Action<LiquidMap.Liquid, BBox, List<Vector3>> emit )
	{
		var slopes = new List<Plane>();
		var planes = new List<Plane>();
		void Visit( int index, BBox bounds )
		{
			if ( index == -1 ) return;
			if ( index < 0 )
			{
				planes.Clear();
				foreach ( var plane in slopes )
				{
					var d = plane.GetDistance( bounds.Center );
					var r = Vector3.Dot( plane.Normal.Abs(), bounds.Size ) * 0.5f;
					if ( d >= r ) return;
					if ( d > -r ) planes.Add( plane );
				}
				var vertices = planes.Count == 0 ? null : Intersections( planes, bounds );
				if ( vertices is null || vertices.Count >= 4 ) emit( (LiquidMap.Liquid)index, bounds, vertices );
				return;
			}

			var node = nodes[index];
			Clip( node.Front, bounds, -node.Normal, -node.Distance );
			Clip( node.Back, bounds, node.Normal, node.Distance );
		}

		void Clip( int child, BBox bounds, Vector3 normal, float distance )
		{
			if ( child == -1 ) return;
			for ( int axis = 0; axis < 3; axis++ )
			{
				if ( normal[(axis + 1) % 3] != 0 || normal[(axis + 2) % 3] != 0 ) continue;
				if ( normal[axis] == 1 ) bounds.Maxs[axis] = MathF.Min( bounds.Maxs[axis], distance );
				else if ( normal[axis] == -1 ) bounds.Mins[axis] = MathF.Max( bounds.Mins[axis], -distance );
				else continue;
				if ( bounds.Maxs[axis] > bounds.Mins[axis] ) Visit( child, bounds );
				return;
			}
			slopes.Add( new Plane( normal, distance ) );
			Visit( child, bounds );
			slopes.RemoveAt( slopes.Count - 1 );
		}

		Visit( root, world );
	}

	private static List<Vector3> Intersections( List<Plane> planes, BBox bounds )
	{
		for ( int axis = 0; axis < 3; axis++ )
		{
			var normal = Vector3.Zero;
			normal[axis] = 1;
			planes.Add( new Plane( normal, bounds.Maxs[axis] ) );
			planes.Add( new Plane( -normal, -bounds.Mins[axis] ) );
		}
		var points = new List<Vector3>();
		for ( int a = 0; a < planes.Count; a++ )
		for ( int b = 0; b < a; b++ )
		for ( int c = 0; c < b; c++ )
		{
			if ( Plane.GetIntersection( planes[a], planes[b], planes[c] ) is not { } point ) continue;
			bool inside = true;
			foreach ( var plane in planes )
				if ( plane.GetDistance( point ) > 0.01f ) { inside = false; break; }
			if ( inside && !points.Contains( point ) ) points.Add( point );
		}
		return points;
	}
}

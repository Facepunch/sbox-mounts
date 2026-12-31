using System;

namespace Descent;

internal sealed partial class RetailMine
{
	// Preserve 16.16 coordinates through topology and mask calculations (VECMAT.ASM).
	internal readonly partial record struct Point( int X, int Y, int Z )
	{
		// POINTS.ASM adds view X to the screen center. Positive mine X is
		// therefore camera right (-Y in s&box), unlike the addon's model space.
		internal Vector3 Direction => PolyModelLoader.ToSbox( new Vector3( -X, Y, Z ) ) / 65536f;
		internal static Point FromWorldAxes( Vector3 v ) =>
			new( (int)MathF.Round( -v.y ), (int)MathF.Round( v.z ), (int)MathF.Round( v.x ) );
		internal Vector3 Position => Direction * PolyModelLoader.UnitScale;
		public static Point operator -( Point a, Point b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z );
		internal int Dot( Point b ) => (int)(((long)X * b.X + (long)Y * b.Y + (long)Z * b.Z) >> 16);

		Point Adjust()
		{
			int bits = Math.Abs( X ) | Math.Abs( Y ) | Math.Abs( Z );
			if ( bits == 0 ) return this;
			int shift = 0;
			if ( bits >= 0x40000 )
			{
				while ( (bits & 0xf00000) != 0 ) { bits >>= 4; shift += 4; }
				while ( bits >= 0x40000 ) { bits >>= 2; shift += 2; }
				return new( X >> shift, Y >> shift, Z >> shift );
			}
			while ( bits < 0x1000 ) { bits <<= 4; shift += 4; }
			while ( bits < 0x8000 ) { bits <<= 2; shift += 2; }
			return new( X << shift, Y << shift, Z << shift );
		}

		internal static Point Normal( Point a, Point b, Point c )
		{
			Point u = (b - a).Adjust(), v = (c - b).Adjust();
			long x = ((long)u.Y * v.Z - (long)u.Z * v.Y) >> 16;
			long y = ((long)u.Z * v.X - (long)u.X * v.Z) >> 16;
			long z = ((long)u.X * v.Y - (long)u.Y * v.X) >> 16;
			long length = (long)Math.Ceiling( Math.Sqrt( x * x + y * y + z * z ) );
			if ( length == 0 ) return default;
			return new( (int)((x << 16) / length), (int)((y << 16) / length), (int)((z << 16) / length) );
		}
	}

	internal enum Shape { Quad, Split02, Split13 }
	const int Tolerance = 250;
	internal readonly record struct PlanePair( Shape Shape, Point Origin, Point First, Point Second, bool PokesOut )
	{
		// GAMESEG.C get_side_dists and get_seg_masks. Negative means outside.
		internal int Outside( Point point, int radius = 0 )
		{
			var delta = point - Origin;
			int a = delta.Dot( First ) - radius;
			if ( Shape == Shape.Quad ) return a < -Tolerance ? a : 0;
			int b = delta.Dot( Second ) - radius;
			if ( a < -Tolerance && b < -Tolerance ) return (a + b) / 2;
			if ( !PokesOut ) return 0;
			return Math.Min( a, b ) < -Tolerance ? Math.Min( a, b ) : 0;
		}
	}

	static readonly byte[] Order = [7, 6, 2, 3, 0, 4, 7, 3, 0, 1, 5, 4, 2, 6, 5, 1, 4, 5, 6, 7, 3, 2, 1, 0];
	internal int Corner( int segment, int side, int i ) => Segments.Span[segment].Vertices.Span[Order[side * 4 + i]];

	Point SortedNormal( int a, int b, int c, int d, out int low, out int high, out bool reverse )
	{
		Span<int> ids = stackalloc int[] { a, b, c, d };
		Span<int> order = stackalloc int[] { 0, 1, 2, 3 };
		for ( int i = 1; i < 4; i++ )
			for ( int j = 0; j < i; j++ )
				if ( ids[j] > ids[i] )
				{
					(ids[j], ids[i]) = (ids[i], ids[j]);
					(order[j], order[i]) = (order[i], order[j]);
				}
		low = ids[0];
		high = ids[3];
		reverse = (order[0] + 3) % 4 == order[1] || (order[1] + 3) % 4 == order[2];
		return Point.Normal( Points.Span[low], Points.Span[ids[1]], Points.Span[ids[2]] );
	}

	Point Triangle( int a, int b, int c, int child )
	{
		if ( child < 0 ) return Point.Normal( Points.Span[a], Points.Span[b], Points.Span[c] );
		var n = SortedNormal( a, b, c, 32767, out _, out _, out bool reverse );
		return reverse ? new Point() - n : n;
	}

	PlanePair BuildPlanes( short[] vertices, int side, int child )
	{
		int a = vertices[Order[side * 4]], b = vertices[Order[side * 4 + 1]];
		int c = vertices[Order[side * 4 + 2]], d = vertices[Order[side * 4 + 3]];
		var p = Points.Span;
		var raw = SortedNormal( a, b, c, d, out int low, out int high, out bool reverse );
		var normal = reverse ? new Point() - raw : raw;
		var quad = new PlanePair( Shape.Quad, p[low], normal, normal, false );
		if ( Math.Abs( (p[high] - p[low]).Dot( raw ) ) <= Tolerance ) return quad;
		bool split02 = child >= 0 ? low == a || low == c : Point.Normal( p[a], p[b], p[c] ).Dot( p[d] - p[b] ) >= 0;
		var n0 = split02 ? Triangle( a, b, c, child ) : Triangle( a, b, d, child );
		var n1 = split02 ? Triangle( a, c, d, child ) : Triangle( b, c, d, child );
		var origin = p[split02 ? Math.Min( a, c ) : Math.Min( b, d )];
		int dist0 = (p[split02 ? b : a] - origin).Dot( n1 );
		int dist1 = (p[split02 ? d : c] - origin).Dot( n0 );
		static int Sign( int v ) => v > Tolerance ? 1 : v < -(Tolerance + 1) ? -1 : 0;
		if ( Sign( dist0 ) == 0 || Sign( dist0 ) != Sign( dist1 ) ) return quad;
		return new( split02 ? Shape.Split02 : Shape.Split13, origin, n0, n1, dist0 > Tolerance );
	}

	internal int SideMask( Point p, int segment, int radius = 0 )
	{
		int mask = 0;
		for ( int i = 0; i < 6; i++ )
			if ( GetSide( segment, i ).Planes.Outside( p, radius ) < 0 ) mask |= 1 << i;
		return mask;
	}

	internal int FindSegment( Point p, int hint = -1 )
	{
		if ( (uint)hint < Segments.Length )
		{
			if ( SideMask( p, hint ) == 0 ) return hint;
			Span<byte> seen = stackalloc byte[Segments.Length];
			seen.Clear();
			int result = Trace( p, hint, seen );
			if ( result >= 0 ) return result;
		}
		for ( int i = 0; i < Segments.Length; i++ )
			if ( SideMask( p, i ) == 0 ) return i;
		return -1;
	}

	int Trace( Point p, int segment, Span<byte> seen )
	{
		seen[segment] = 1;
		while ( true )
		{
			int best = 0, next = -1;
			bool inside = true;
			for ( int i = 0; i < 6; i++ )
			{
				var side = GetSide( segment, i );
				int distance = side.Planes.Outside( p );
				if ( distance >= 0 ) continue;
				inside = false;
				if ( side.Child < 0 || seen[side.Child] != 0 || distance >= best ) continue;
				best = distance;
				next = side.Child;
			}
			if ( inside ) return segment;
			if ( next < 0 ) return -1;
			int result = Trace( p, next, seen );
			if ( result >= 0 ) return result;
		}
	}
}

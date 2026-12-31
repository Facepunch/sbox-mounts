using System;

namespace Descent;

internal sealed partial class RetailMine
{
	internal readonly partial record struct Point
	{
		public static Point operator +( Point a, Point b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
		internal int At( int i ) => i == 0 ? X : i == 1 ? Y : Z;
		internal int Length => (int)Math.Ceiling( Math.Sqrt( (long)X * X + (long)Y * Y + (long)Z * Z ) );
		internal Point Scale( int k ) => new( Product( X, k ), Product( Y, k ), Product( Z, k ) );
		internal Point Ratio( int n, int d ) => new( (int)((long)X * n / d), (int)((long)Y * n / d), (int)((long)Z * n / d) );
		internal Point Unit( int length ) => length == 0 ? default : Ratio( 65536, length );
		internal Point QuickUnit() => Unit( QuickLength() );
		internal int QuickLength()
		{
			int a = Math.Abs( X ), b = Math.Abs( Y ), c = Math.Abs( Z );
			if ( a < b ) (a, b) = (b, a);
			if ( b < c ) (b, c) = (c, b);
			if ( a < b ) (a, b) = (b, a);
			int tail = (b >> 2) + (c >> 3);
			return a + tail + (tail >> 1);
		}
		internal Point CrossProduct( Point v ) => new(
			(int)(((long)Y * v.Z - (long)Z * v.Y) >> 16),
			(int)(((long)Z * v.X - (long)X * v.Z) >> 16),
			(int)(((long)X * v.Y - (long)Y * v.X) >> 16) );
	}
	static int Product( int a, int b ) => (int)(((long)a * b) >> 16);
	static int Quotient( int a, int b ) => (int)(((long)a << 16) / b);

	// FVI.C check_point_to_face projects onto the two axes perpendicular to
	// the dominant normal axis. Only the first violated edge is considered.
	static int OutsideEdge( ReadOnlySpan<Point> vertices, Point point, Point normal )
	{
		int x = Math.Abs( normal.X ), y = Math.Abs( normal.Y ), z = Math.Abs( normal.Z );
		int axis = x > y ? (x > z ? 0 : 2) : (y > z ? 1 : 2);
		int i = (axis + 2) % 3, j = (axis + 1) % 3;
		if ( normal.At( axis ) <= 0 ) (i, j) = (j, i);
		for ( int k = 0; k < vertices.Length; k++ )
		{
			var edge = vertices[(k + 1) % vertices.Length] - vertices[k];
			var v = point - vertices[k];
			if ( Product( v.At( i ), edge.At( j ) ) - Product( v.At( j ), edge.At( i ) ) < 0 ) return k;
		}
		return -1;
	}

	static int Determinant( Point a, Point b, Point c ) =>
		Product( a.X, Product( b.Y, c.Z ) ) - Product( a.X, Product( b.Z, c.Y ) )
		- Product( a.Y, Product( b.X, c.Z ) ) + Product( a.Y, Product( b.Z, c.X ) )
		+ Product( a.Z, Product( b.X, c.Y ) ) - Product( a.Z, Product( b.Y, c.X ) );

	static bool EdgeContact( Point a, Point b, Point start, Point move, int radius, out Point hit )
	{
		hit = default;
		int length = (b - a).Length, distance = move.Length;
		var edge = (b - a).Unit( length );
		var direction = move.Unit( distance );
		var cross = edge.CrossProduct( direction );
		int square = cross.Dot( cross );
		if ( square == 0 ) return false;
		int along = Quotient( Determinant( start - a, direction, cross ), square );
		int time = Quotient( Determinant( start - a, edge, cross ), square );
		if ( time < 0 || time > distance + radius ) return false;
		var closest = a + edge.Scale( Math.Clamp( along, 0, length ) );
		var center = start + direction.Scale( Math.Min( time, distance ) );
		if ( (closest - center).Length >= radius * 15 / 20 ) return false;
		hit = start + direction.Scale( time - radius );
		return true;
	}

	bool Contact( int segment, int side, int face, Point start, Point move, int radius, Point normal, out Point hit )
	{
		hit = default;
		var planes = GetSide( segment, side ).Planes;
		int count = planes.Shape == Shape.Quad ? 4 : 3;
		int first = (planes.Shape == Shape.Split13 ? 3 : 0) + 2 * face;
		Span<Point> corners = stackalloc Point[count];
		for ( int j = 0; j < count; j++ ) corners[j] = Points.Span[Corner( segment, side, (first + j) % 4 )];
		int num = normal.Dot( start - planes.Origin ) - radius;
		if ( num < -Tolerance && OutsideEdge( corners, start, normal ) is int e && e >= 0 )
			return EdgeContact( corners[e], corners[(e + 1) % count], start, move, radius, out hit );
		int den = -normal.Dot( move );
		if ( den == 0 || (den > 0 ? num > den || (-num >> 15) >= den : num < den) ||
			Math.Abs( (long)num ) / 32768 >= Math.Abs( (long)den ) ) return false;
		int k = Quotient( num, den );
		if ( Math.Abs( (long)move.X * k ) >= 1L << 47 || Math.Abs( (long)move.Y * k ) >= 1L << 47 ||
			Math.Abs( (long)move.Z * k ) >= 1L << 47 ) return false;
		hit = start + move.Ratio( num, den );
		var projected = hit + normal.Scale( -radius );
		int edge = OutsideEdge( corners, projected, normal );
		if ( edge < 0 ) return true;
		var delta = corners[(edge + 1) % count] - corners[edge];
		int length = delta.Length;
		var unit = delta.Unit( length );
		int d = unit.Dot( projected - corners[edge] );
		return d >= 0 && d <= length && (projected - (corners[edge] + unit.Scale( d ))).Length <= radius;
	}

	internal readonly record struct TraceResult( Point Position, Point Normal, int Segment, int WallSegment, int Side, int Count )
	{
		internal bool Blocked => Side >= 0;
	}
	internal delegate bool Permeable( int segment, int side, int face, Point point );
	// One bounded traversal per query. Each visited child stores its predecessor
	// so a rejected branch cannot fire triggers. No mutable scratch on the mine.
	internal TraceResult Sweep( MineWalls walls, int segment, Point start, Point end, int radius, Span<int> path, Permeable transparent = null )
	{
		Span<int> visited = stackalloc int[100];
		Span<int> parents = stackalloc int[100];
		Span<int> cursor = stackalloc int[100];
		visited[0] = segment;
		parents[0] = -1;
		cursor[0] = 0;
		int current = 0, count = 1, best = int.MaxValue, winner = 0;
		var move = end - start;
		var result = new TraceResult( end, default, -1, -1, -1, 0 );
		while ( current >= 0 )
		{
			int s = visited[current];
			if ( cursor[current] == 0 && !result.Blocked && SideMask( end, s ) == 0 )
			{
				result = result with { Segment = s };
				winner = current;
			}
			if ( cursor[current] >= 12 ) { current = parents[current]; continue; }
			int bit = cursor[current]++, i = bit / 2, face = bit % 2;
			var side = GetSide( s, i );
			int entry = parents[current] < 0 ? -2 : visited[parents[current]];
			if ( side.Child == entry ) continue;
			if ( face == 1 && side.Planes.Shape == Shape.Quad ) continue;
			var normal = face == 0 ? side.Planes.First : side.Planes.Second;
			if ( (end - side.Planes.Origin).Dot( normal ) - radius >= -Tolerance ) continue;
			if ( !Contact( s, i, face, start, move, radius, normal, out var point ) ) continue;
			if ( walls.CanFly( s, i ) || side.Child >= 0 && transparent?.Invoke( s, i, face, point ) == true )
			{
				if ( visited[..count].Contains( side.Child ) ) continue;
				if ( count >= 99 ) break;
				visited[count] = side.Child;
				parents[count] = current;
				cursor[count] = 0;
				current = count++;
				continue;
			}
			int distance = (point - start).Length;
			if ( distance >= best ) continue;
			best = distance;
			winner = current;
			result = new( point, normal, SideMask( point, s ) == 0 ? s : -1, s, i, 0 );
		}
		int target = result.Segment >= 0 ? result.Segment : FindSegment( result.Position, segment );
		if ( target < 0 && radius != 0 ) return Sweep( walls, segment, start, end, 0, path, transparent );
		int size = 0;
		for ( int j = winner; j >= 0 && size < path.Length; j = parents[j] ) path[size++] = visited[j];
		path[..size].Reverse();
		int stop = path[..size].IndexOf( target );
		if ( stop >= 0 ) size = stop + 1;
		else if ( target >= 0 && size < path.Length ) path[size++] = target;
		return result with { Segment = target, Count = size };
	}
}

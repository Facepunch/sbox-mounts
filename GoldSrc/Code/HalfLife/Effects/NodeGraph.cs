using System;
using System.IO;

namespace GoldSrc.HalfLife;

// Version 16 .nod files store the 32-bit SDK CGraph, CNode, CLink and DIST_INFO records verbatim.
internal sealed class NodeGraph
{
	const int Header = 4 + 8396, NodeSize = 88, LinkSize = 24, SortSize = 16;
	readonly byte[] _data;
	readonly int _count, _links, _linkStart, _routes, _routeSize;

	internal NodeGraph( byte[] data )
	{
		_data = data;
		if ( data.Length < Header || Int( 0 ) != 16 ) throw Invalid();
		_count = Int( 28 );
		_links = Int( 32 );
		_routeSize = Int( 36 );
		if ( _count <= 0 || _links < 0 || _routeSize < 0 ||
			Header + (long)_count * (NodeSize + SortSize) + (long)_links * LinkSize + _routeSize > data.Length ) throw Invalid();
		_linkStart = Header + _count * NodeSize;
		_routes = _linkStart + _links * LinkSize + _count * SortSize;
	}

	static InvalidDataException Invalid() => new( "Invalid Half-Life node graph." );
	int Int( int offset ) => BitConverter.ToInt32( _data, offset );
	Vector3 Position( int offset ) => new( BitConverter.ToSingle( _data, offset ), BitConverter.ToSingle( _data, offset + 4 ), BitConverter.ToSingle( _data, offset + 8 ) );
	int Node( int index ) => Header + index * NodeSize;

	internal List<Vector3> Routes( int hull, Vector3 origin, Func<Vector3, bool> visible )
	{
		var root = -1;
		var best = float.PositiveInfinity;
		for ( int i = 0; i < _count; i++ )
		{
			int node = Node( i );
			if ( (Int( node + 28 ) & (hull == 3 ? 2 : 5)) == 0 ) continue;
			var peek = Position( node + 12 );
			var distance = origin.DistanceSquared( peek );
			if ( distance >= best || !visible( peek ) ) continue;
			best = distance;
			root = i;
		}

		List<Vector3> points = [];
		if ( root < 0 ) return points;
		List<(int From, int To)> edges = [];
		HashSet<(int, int)> seen = [];
		void Add( int from )
		{
			if ( edges.Count >= 128 ) return;
			if ( (uint)from >= _count ) throw Invalid();
			int to = Next( from, root, hull );
			if ( from == to || !seen.Add( (Math.Min( from, to ), Math.Max( from, to )) ) ) return;
			edges.Add( (from, to) );
			points.Add( Position( Node( from ) ) + Vector3.Up * 8 );
			points.Add( Position( Node( to ) ) + Vector3.Up * 8 );
		}
		void Visit( int index )
		{
			Add( index );
			int first = Int( Node( index ) + 36 ), count = Int( Node( index ) + 32 );
			if ( first < 0 || count < 0 || first > _links - count ) throw Invalid();
			for ( int i = first; i < first + count && edges.Count < 128; i++ )
				Add( Int( _linkStart + i * LinkSize + 4 ) );
		}
		if ( _count < 128 )
			for ( int i = 0; i < _count; i++ ) Add( i );
		else
		{
			Visit( root );
			for ( int i = 0; i < edges.Count && edges.Count < 128; i++ )
			{
				Visit( edges[i].From );
				Visit( edges[i].To );
			}
		}
		return points;
	}

	int Next( int from, int destination, int hull )
	{
		int pos = Int( Node( from ) + 40 + hull * 8 );
		int remaining = destination + 1;
		while ( (uint)pos < _routeSize )
		{
			int run = (sbyte)_data[_routes + pos++];
			if ( run < 0 )
			{
				remaining += run;
				if ( remaining <= 0 ) return destination;
				continue;
			}
			if ( pos >= _routeSize ) break;
			int delta = (sbyte)_data[_routes + pos++];
			remaining -= run + 1;
			if ( remaining <= 0 ) return ((from + delta) % _count + _count) % _count;
		}
		throw Invalid();
	}
}

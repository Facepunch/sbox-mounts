using System;
using System.Collections.Generic;
using System.Numerics;

namespace Prey.Apex;

using Vector3 = System.Numerics.Vector3;

/// <summary>A sheet of triangles that strands are laid over.</summary>
internal sealed class ApexSurface
{
	/// <summary>A place on it, and which way is up from there.</summary>
	public readonly record struct Spot( int Triangle, Vector3 At, Vector3 Up );

	readonly Vector3[] places;
	readonly int[] indices, same;
	readonly Dictionary<(int, int), (int First, int Second)> beside = new();
	readonly float[] areas;
	readonly Vector3[] ups;

	/// <param name="fine">How near to each other corners are for being one.</param>
	public ApexSurface( Vector3[] places, int[] indices, float fine )
	{
		(this.places, this.indices) = (places, indices);
		int count = indices.Length / 3;
		(same, areas, ups) = (new int[places.Length], new float[count], new Vector3[count]);
		var known = new Dictionary<(int, int, int), int>();
		for ( int i = 0; i < same.Length; i++ )
		{
			var p = places[i] / fine;
			var key = ((int)MathF.Round( p.X ), (int)MathF.Round( p.Y ), (int)MathF.Round( p.Z ));
			if ( !known.TryGetValue( key, out same[i] ) )
				known[key] = same[i] = i;
		}
		float all = 0;
		for ( int i = 0; i < count; i++ )
		{
			var a = places[Corner( i, 0 )];
			var up = Vector3.Cross( places[Corner( i, 1 )] - a, places[Corner( i, 2 )] - a );
			float large = up.Length();
			areas[i] = all += large;
			ups[i] = large > 1e-3f ? up / large : Vector3.UnitZ;
			for ( int c = 0; c < 3; c++ )
			{
				int x = Corner( i, c ), y = Corner( i, c + 1 );
				var edge = (Math.Min( x, y ), Math.Max( x, y ));
				beside[edge] = beside.TryGetValue( edge, out var there ) ? (there.First, i) : (i, -1);
			}
		}
	}

	int Corner( int triangle, int corner ) => same[indices[triangle * 3 + corner % 3]];

	Vector3 Middle( int triangle ) => (places[Corner( triangle, 0 )] + places[Corner( triangle, 1 )] + places[Corner( triangle, 2 )]) / 3;

	/// <summary>Somewhere on it, everywhere as likely.</summary>
	public Spot Pick( Random random )
	{
		int at = Array.BinarySearch( areas, random.NextSingle() * areas[^1] );
		at = Math.Min( at < 0 ? ~at : at, areas.Length - 1 );
		return new( at, Middle( at ), ups[at] );
	}

	/// <summary>Goes over it from a place, to its end or until there's nowhere to go to.</summary>
	/// <param name="goes">Which way, from each place. Nowhere to stop.</param>
	/// <param name="swirl">How much it goes to and fro.</param>
	public void Walk( Spot from, Func<Vector3, Vector3> goes, float swirl, int most, List<Spot> to )
	{
		var (triangle, at, up) = from;
		for ( int i = 0; i < most; i++ )
		{
			var way = goes( at );
			if ( way == default )
				return;
			way = Vector3.Transform( way, Quaternion.CreateFromAxisAngle( up, swirl * MathF.Sin( i * 0.5f + swirl * 9 ) ) );
			way -= up * Vector3.Dot( way, up );
			if ( way.LengthSquared() < 1e-4f )
				return;
			way = Vector3.Normalize( way );
			// Where it leaves this triangle
			float nearest = float.MaxValue;
			int through = -1;
			for ( int c = 0; c < 3; c++ )
			{
				var a = places[Corner( triangle, c )];
				var edge = places[Corner( triangle, c + 1 )] - a;
				var outward = Vector3.Cross( edge, ups[triangle] );
				float speed = Vector3.Dot( way, outward );
				if ( speed <= 1e-5f * edge.Length() )
					continue;
				float far = Vector3.Dot( a - at, outward ) / speed;
				if ( far < nearest )
					(nearest, through) = (MathF.Max( far, 0 ), c);
			}
			if ( through < 0 )
				return;
			at += way * nearest;
			to.Add( new( triangle, at, up ) );
			int x = Corner( triangle, through ), y = Corner( triangle, through + 1 );
			var (first, second) = beside[(Math.Min( x, y ), Math.Max( x, y ))];
			int next = first == triangle ? second : first;
			if ( next < 0 )
				return;
			// The same side of it, whichever way that triangle was made
			up = Vector3.Dot( ups[next], up ) < 0 ? -ups[next] : ups[next];
			triangle = next;
			at += (Middle( next ) - at) * 0.06f;
		}
	}

	/// <summary>How much of each of its triangle's corners a place has.</summary>
	public Vector3 Parts( int triangle, Vector3 at )
	{
		Vector3 a = places[indices[triangle * 3]], b = places[indices[triangle * 3 + 1]] - a, c = places[indices[triangle * 3 + 2]] - a, p = at - a;
		float bb = Vector3.Dot( b, b ), bc = Vector3.Dot( b, c ), cc = Vector3.Dot( c, c ), pb = Vector3.Dot( p, b ), pc = Vector3.Dot( p, c ), all = bb * cc - bc * bc;
		if ( all < 1e-6f )
			return new( 1, 0, 0 );
		float v = Math.Clamp( (cc * pb - bc * pc) / all, 0, 1 ), w = Math.Clamp( (bb * pc - bc * pb) / all, 0, 1 );
		return new( 1 - v - w, v, w );
	}
}

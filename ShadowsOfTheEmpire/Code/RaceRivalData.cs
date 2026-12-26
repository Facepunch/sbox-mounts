using System;
using Sandbox;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Shared by every race instance, no actor or scene references.
	internal sealed class RivalData
	{
		internal readonly record struct Node( Vector3 Position, Vector3 Axis, int Count, int First, int Other, int Third = 0 );
		internal readonly record struct Setup( RivalRoute Route, float Drive, float Gap, Vector3 Position, Vector3 Forward );
		internal readonly Node[] Nodes = new Node[205];
		internal readonly Setup[] Starts = new Setup[11];
	}

	internal RivalData ReadRivals()
	{
		var group = ReadGroups().Find( g => g.Type == 0x42696b65 );
		Require( group.Count == 11 && group.Stride == 328 );
		var result = new RivalData();
		int route = objectOrigin + Big( objectOrigin + 20 ) - 4;
		for ( int i = 0; i < result.Nodes.Length; ++i )
		{
			int q = route + i * 84;
			int n = Big( q ), a = Big( q + 8 ), b = Big( q + 12 );
			Require( n == (i switch { 15 or 28 or 44 => 2, 204 => 0, _ => 1 }) );
			Require( (uint)a < 205 && (n < 2 || (uint)b < 205) );
			result.Nodes[i] = new( Position( q + 56, true ), Position( q + 68, true ), n, a, b );
		}
		for ( int i = 1; i < 11; ++i )
		{
			int p = objectOrigin + group.Offset + group.Stride * i - 4;
			float F( int offset ) => BitConverter.Int32BitsToSingle( Big( p + offset ) );
			Require( Big( p + 0x110 ) == (i == 1 ? 0 : group.Offset + (i - 1) * group.Stride) &&
				Big( p + 0xe0 ) == (i == 1 ? 0 : 2) && Big( p + 0x128 ) == 100 &&
				Big( p + 0x11c ) == 0 && F( 0x114 ) == (i == 1 ? 0 : i is 8 or 9 ? 2 : 1) );
			var path = new RivalRoute
			{
				A = Big( p + 0x7c ), B = Big( p + 0x80 ), C = Big( p + 0x84 ), D = Big( p + 0x88 ),
				Fraction = F( 0x74 ), Scale = F( 0x78 ), Choice = Big( p + 0x94 )
			};
			Require( path.Choice == (i + 1) % 2 );
			// LStr, 43A93D. The remaining slots copy their predecessor on first update.
			if ( i <= 2 ) (path.A, path.B, path.C, path.D, path.Fraction) = (i - 1, i, i + 1, i + 2, 0);
			result.Starts[i] = new( path, F( 0x70 ), F( 0x114 ), Position( p + 8, true ), Position( p + 0x30, true ) );
		}
		return result;
	}
}

// 44F960 and 44FB90. A formation slot can advance several segments
// in one tick. Each rider keeps its own branch choice at Bike+94.
internal struct RivalRoute
{
	internal int A, B, C, D, Choice;
	internal float Fraction, Scale;
	bool end;

	internal void Follow( in RivalRoute parent )
	{
		(A, B, C, D, Fraction, Scale) = (parent.A, parent.B, parent.C, parent.D, parent.Fraction, 200);
	}

	internal void Advance( LevelData.RivalData.Node[] nodes, float drive, double dt,
		out Vector3 point, out Vector3 direction, out Vector3 up )
	{
		if ( !end )
		{
			float delta = (float)(drive * dt);
			// 44F9A0. A negative initial scale samples the start before motion.
			Fraction += Scale >= .0001f ? (float)(200.0 * delta / Scale) : Scale < 0 ? 0 : 1;
			while ( Fraction > 1 )
			{
				var node = nodes[D];
				if ( node.Count == 0 ) { end = true; Fraction = 1; break; }
				Fraction -= 1;
				int next = (Choice % node.Count) switch { 0 => node.First, 1 => node.Other, _ => node.Third };
				(A, B, C, D) = (B, C, D, next);
			}
		}
		float t = Fraction, u = t * t, v = (float)((double)t * t * t);
		float a = -v / 6 + .5f * u - .5f * t + 1f / 6, b = .5f * v - u + 2f / 3;
		float c = -.5f * v + .5f * u + .5f * t + 1f / 6, d = v / 6;
		var p = nodes[A]; var q = nodes[B]; var r = nodes[C]; var s = nodes[D];
		point = p.Position * a + q.Position * b + r.Position * c + s.Position * d;
		up = p.Axis * a + q.Axis * b + r.Axis * c + s.Axis * d;
		Vector3 Tangent( float f )
		{
			float f2 = f * f;
			return p.Position * (-.5f * f2 + f - .5f) + q.Position * (1.5f * f2 - 2 * f) +
				r.Position * (-1.5f * f2 + f + .5f) + s.Position * (.5f * f2);
		}
		var tangent = Tangent( t );
		Scale = tangent.Length;
		direction = (Scale < .0001 ? Tangent( t < .5f ? .001f : .999f ) : tangent).Normal;
	}
}

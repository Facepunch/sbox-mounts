using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// 49CE68 and 48074D. Keep only addressable samples, never the PE reader.
	internal HothGround ReadHothGround()
	{
		const int stride = 0x11c80;
		Require( Big( objectOrigin + 24 ) == 3 );
		int first = Payload( Big( objectOrigin + 28 ), 3 * stride - 4 ) - 4;
		var layers = new HothGround.Grid[3];
		for ( int i = 0; i < layers.Length; i++ )
		{
			int p = first + stride * i;
			Require( Big( p ) == -65536 && Big( p + 28 ) == (i == 0 ? 65536 : 0) );
			var bounds = Position( p + 4, true );
			var spacing = Position( p + 16, true );
			bool plane = i == 2;
			Require( bounds == (plane ? new Vector3(3500,-3500,3500) : new Vector3(3625,-3500,3625)) );
			Require( spacing == (plane ? new Vector3(-3500,7000,7000) : new Vector3(-3625,125,125)) );
			// The upper boundary is inclusive. Its triangle still reads adjacent samples.
			int columns = (int)((bounds.x - bounds.y) / spacing.y) + 2;
			int rows = (int)((bounds.z - spacing.x) / spacing.z) + 2;
			var samples = new float[columns * rows];
			for ( int x = 0; x < columns; x++ )
			for ( int y = 0; y < rows; y++ )
			{
				float z = BitConverter.Int32BitsToSingle( Big( p + 32 + 4 * (70 * x + y) ) );
				Require( float.IsFinite( z ) );
				samples[x * rows + y] = z;
			}
			layers[i] = new( bounds, spacing, i == 0, rows, samples );
		}
		return new HothGround( layers );
	}
}

// PC point query only. Swept contacts at 465870 use a separate path.
internal sealed class HothGround( HothGround.Grid[] layers )
{
	internal const float Missing = -10000;
	internal readonly record struct Grid( Vector3 Bounds, Vector3 Spacing, bool Rising, int Rows, float[] Samples );

	// Only whole cells inside the source bounds have area. The extra samples
	// used for point queries right on the upper edge do not extend the mesh.
	internal void Triangles( Action<Vector3, Vector3, Vector3> emit )
	{
		foreach ( var g in layers )
		{
			Vector3 Point( int x, int y ) => new( g.Bounds.y + x * g.Spacing.y,
				g.Spacing.x + y * g.Spacing.z, g.Samples[x * g.Rows + y] );
			void Face( Vector3 a, Vector3 b, Vector3 c )
			{
				if ( a.z != Missing && b.z != Missing && c.z != Missing ) emit( a, b, c );
			}
			for ( int x = 0; x < g.Samples.Length / g.Rows - 2; x++ )
			for ( int y = 0; y < g.Rows - 2; y++ )
			{
				var a = Point( x, y );
				var b = Point( x, y + 1 );
				var c = Point( x + 1, y );
				var d = Point( x + 1, y + 1 );
				if ( g.Rising ) { Face( a, c, d ); Face( a, d, b ); }
				else { Face( a, c, b ); Face( b, c, d ); }
			}
		}
	}

	// 465440 chooses the highest valid triangle. Ties retain the first normal.
	internal float Height( float x, float y, out Vector3 normal, out Vector3 forward )
	{
		normal = Vector3.Up;
		forward = Vector3.Left;
		float best = Missing;
		foreach ( var g in layers )
		{
			if ( !(x >= g.Bounds.y && x <= g.Bounds.x && y >= g.Spacing.x && y <= g.Bounds.z) ) continue;
			float u = (x - g.Bounds.y) / g.Spacing.y;
			float v = (y - g.Spacing.x) / g.Spacing.z;
			int n = (int)u * g.Rows + (int)v;
			u -= (int)u;
			v -= (int)v;
			float a = g.Samples[n], b = g.Samples[n + 1], c = g.Samples[n + g.Rows], d = g.Samples[n + g.Rows + 1];
			float z, dx, dy;
			if ( g.Rising ) // 465180
			{
				float middle = v >= u ? b : c;
				if ( a == Missing || middle == Missing || d == Missing ) continue;
				dx = v >= u ? d - b : c - a;
				dy = v >= u ? b - a : d - c;
				z = (float)(a + ((double)dx * u + (double)dy * v));
			}
			else if ( (double)u + v <= 1 )
			{
				if ( a == Missing || b == Missing || c == Missing ) continue;
				dx = c - a;
				dy = b - a;
				z = (float)(a + ((double)dx * u + (double)dy * v));
			}
			else
			{
				if ( b == Missing || c == Missing || d == Missing ) continue;
				dx = d - b;
				dy = d - c;
				z = (float)(d - ((double)dx * (1 - u) + (double)dy * (1 - v)));
			}
			if ( z <= best ) continue;
			best = z;
			// 4653B5 uses d-c for the second normal component on the rising lower half.
			float ny = g.Rising && v < u ? dy : -dy;
			normal = new Vector3( -dx * g.Spacing.z, ny * g.Spacing.y, g.Spacing.y * g.Spacing.z ).Normal;
			forward = new Vector3( 0, g.Spacing.z, dy ).Normal;
		}
		return best;
	}
}

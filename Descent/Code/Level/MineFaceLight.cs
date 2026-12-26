using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

public sealed partial class DescentLevel
{
	sealed partial class LightView
	{
		// Each rendered side has two mesh triangles but RENDER.C may send
		// both through a single clipped polygon. Four triangle offsets per
		// texel, then at most eight corners per convex clipped polygon.
		// Each polygon has n projected corners followed by n UV/depth records.
		readonly int _header;
		readonly Vector4[] _polygons;
		readonly Texture _faces;
		int _used;
		Point _look;
		readonly int[] _faceSegments = new int[500];
		readonly int[] _faceDepth = new int[500];
		int _faceCount, _faceFlash;

		internal void ClearFaces()
		{
			if ( _faceCount == 0 ) return;
			_faceCount = 0;
			Array.Clear( _polygons, 0, _header );
			UploadFaces( _header );
		}

		void UploadFaces( int length )
		{
			int height = (length + 255) / 256;
			_faces.Update<Vector4>( _polygons.AsSpan( 0, height * 256 ), 0, 0, 256, height );
		}

		readonly record struct Corner( Point P, int Light, int U, int V )
		{
			internal int Distance( int plane ) => P.Z + ((plane & 1) == 0 ? P.At( plane >> 1 ) : -P.At( plane >> 1 ));
			internal Corner Cut( Corner outside, int a, int b )
			{
				int Interpolate( int x, int y ) => x + (int)(((long)y - x) * a / ((long)a - b));
				return new( new( Interpolate( P.X, outside.P.X ), Interpolate( P.Y, outside.P.Y ),
					Interpolate( P.Z, outside.P.Z ) ), Interpolate( Light, outside.Light ),
					Interpolate( U, outside.U ), Interpolate( V, outside.V ) );
			}
		}

		void DrawFaces( int count, bool dirty )
		{
			if ( !dirty && _faceFlash == _level._materials.FlashScale && count == _faceCount &&
				_list.AsSpan( 0, count ).SequenceEqual( _faceSegments.AsSpan( 0, count ) ) &&
				_segDepth.AsSpan( 0, count ).SequenceEqual( _faceDepth.AsSpan( 0, count ) ) ) return;
			_faceCount = count;
			_faceFlash = _level._materials.FlashScale;
			Array.Copy( _list, _faceSegments, count );
			Array.Copy( _segDepth, _faceDepth, count );
			Array.Clear( _polygons, 0, _header );
			_used = _header;
			for ( int i = 0; i < count; i++ )
				for ( int side = 0; side < 6; side++ )
				{
					int s = _list[i];
					var face = _mine.GetSide( s, side );
					if ( face.Corners.IsEmpty ) continue;
					var planes = face.Planes;
					bool split13 = planes.Shape == RetailMine.Shape.Split13;
					var delta = _eye - _mine.Points.Span[_mine.Corner( s, side, split13 ? 1 : 0 )];
					var dir = delta.Unit( delta.Length );
					int a = dir.Dot( planes.First ), b = dir.Dot( planes.Second );
					int lo = Math.Min( a, b ), hi = Math.Max( a, b );
					if ( hi < 0 ) continue;
					int tri = s * 12 + side * 2;
					bool quad = planes.Shape == RetailMine.Shape.Quad ||
						((lo + 256 > hi || (s != _start && lo > 16384 && hi < lo * 2)) && planes.First.Dot( planes.Second ) >= 61440);
					if ( quad )
					{
						int offset = Polygon( s, side, face, 0, 4, planes.First );
						SetOffset( tri, offset );
						SetOffset( tri + 1, offset );
					}
					else
					{
						int first = split13 ? 3 : 0;
						if ( a >= 0 ) SetOffset( tri, Polygon( s, side, face, first, 3, planes.First ) );
						if ( b >= 0 ) SetOffset( tri + 1, Polygon( s, side, face, first + 2, 3, planes.Second ) );
					}
				}
			UploadFaces( _used );
		}

		void SetOffset( int tri, int offset )
		{
			ref var entry = ref _polygons[tri >> 2];
			entry[tri & 3] = offset;
		}

		int Polygon( int s, int side, RetailMine.Side face, int first, int n, Point normal )
		{
			Span<Corner> src = stackalloc Corner[12], dst = stackalloc Corner[12];
			int reflect = Math.Max( 0, -_look.Dot( normal ) ) >> 1;
			for ( int i = 0; i < n; i++ )
			{
				int j = (first + i) & 3, v = _mine.Corner( s, side, j );
				var delta = _mine.Points.Span[v] - _eye;
				var p = new Point( delta.Dot( _right ), delta.Dot( _up ), delta.Dot( _forward ) );
				int falloff = Math.Max( 0, 4194304 - p.QuickLength() ) >> 5;
				int head = (int)(((long)falloff * (16384 + (reflect >> 1))) >> 17);
				var uv = face.Corners.Span[j];
				int light = (int)(uv.Light * _level._materials.FlashScale) + head + (int)_light[v];
				src[i] = new( p, Math.Min( 65536, light ), (int)(uv.U * 65536), (int)(uv.V * 65536) );
			}

			// CLIPPER.ASM clips the lighting in view space in flag order.
			for ( int plane = 0; plane < 4; plane++ )
			{
				int m = 0;
				var prev = src[n - 1];
				int a = prev.Distance( plane );
				for ( int i = 0; i < n; i++ )
				{
					var cur = src[i];
					int b = cur.Distance( plane );
					if ( a > 0 && b < 0 ) dst[m++] = prev.Cut( cur, a, b );
					if ( a < 0 && b > 0 ) dst[m++] = cur.Cut( prev, b, a );
					if ( b >= 0 ) dst[m++] = cur;
					prev = cur;
					a = b;
				}
				if ( m < 3 || m > 8 ) return 0;
				var tmp = src; src = dst; dst = tmp;
				n = m;
			}
			bool perspective = _segDepth[_index[s]] <= _perspective;
			for ( int i = 0; i < n; i++ )
			{
				var p = src[i].P;
				if ( p.Z <= 0 ) return 0;
				long x = ((long)p.X * 160 << 16) / p.Z, y = ((long)p.Y * 100 << 16) / p.Z;
				_polygons[_used + i] = new( 160 + x / 65536f, 100 + (-y >> 16), src[i].Light, n );
				// NTMAP.C scales UV by 64 after CLIPPER.ASM, then uses
				// fixmul with 12/z for the perspective edge coordinates.
				int z = perspective ? (int)((12L << 32) / Math.Max( p.Z, 256 )) : 65536;
				_polygons[_used + n + i] = new( (int)(((long)src[i].U * z) >> 10),
					(int)(((long)src[i].V * z) >> 10), z, perspective ? 1 : 0 );
			}
			_used += 2 * n;
			return _used - 2 * n;
		}
	}
}

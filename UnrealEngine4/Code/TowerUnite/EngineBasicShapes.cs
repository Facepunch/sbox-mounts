using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>
/// Synthesizes Unreal's built-in /Engine/BasicShapes primitives, which are not shipped in game paks.
/// Coordinates are authored in s&box space and converted to Unreal space so existing mesh winding matches.
/// </summary>
internal static class EngineBasicShapes
{
	public static UeMeshGeometry? TryCreate( string packagePath )
	{
		var name = packagePath[( packagePath.LastIndexOf( '/' ) + 1 )..];
		return name.ToLowerInvariant() switch
		{
			"cube" or "cube1" => Build( name, Cube() ),
			"plane" => Build( name, Plane() ),
			"cylinder" => Build( name, Cylinder() ),
			"cone" => Build( name, Cone() ),
			"sphere" => Build( name, Sphere() ),
			_ => null
		};
	}

	struct Builder
	{
		public List<UeVector3> Positions;
		public List<UeVector3> Normals;
		public List<UeVector2> Uvs;
		public List<uint> Indices;

		public void Triangle( Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc )
		{
			var n = ( na + nb + nc );
			if ( Vector3.Dot( Vector3.Cross( b - a, c - a ), n ) < 0 )
			{
				(b, c) = (c, b);
				(nb, nc) = (nc, nb);
				(ub, uc) = (uc, ub);
			}
			var first = Positions.Count;
			Positions.Add( ToUe( a ) ); Positions.Add( ToUe( b ) ); Positions.Add( ToUe( c ) );
			Normals.Add( ToUe( na ).Normalize() ); Normals.Add( ToUe( nb ).Normalize() ); Normals.Add( ToUe( nc ).Normalize() );
			Uvs.Add( ToUv( ua ) ); Uvs.Add( ToUv( ub ) ); Uvs.Add( ToUv( uc ) );
			Indices.Add( (uint)first ); Indices.Add( (uint)( first + 1 ) ); Indices.Add( (uint)( first + 2 ) );
		}

		public void Quad( Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n0, Vector3 n1, Vector3 n2, Vector3 n3 )
		{
			Triangle( p0, p1, p2, n0, n1, n2, new Vector2( 0, 1 ), new Vector2( 1, 1 ), new Vector2( 1, 0 ) );
			Triangle( p0, p2, p3, n0, n2, n3, new Vector2( 0, 1 ), new Vector2( 1, 0 ), new Vector2( 0, 0 ) );
		}

		static UeVector3 ToUe( Vector3 v ) => new( v.x, -v.y, v.z );
		static UeVector2 ToUv( Vector2 v ) => new( v.x, v.y );
	}

	static Builder NewBuilder() => new()
	{
		Positions = [],
		Normals = [],
		Uvs = [],
		Indices = []
	};

	static UeMeshGeometry Build( string name, Builder b )
	{
		var min = new UeVector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new UeVector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var p in b.Positions )
		{
			min.X = MathF.Min( min.X, p.X ); min.Y = MathF.Min( min.Y, p.Y ); min.Z = MathF.Min( min.Z, p.Z );
			max.X = MathF.Max( max.X, p.X ); max.Y = MathF.Max( max.Y, p.Y ); max.Z = MathF.Max( max.Z, p.Z );
		}
		return new UeMeshGeometry
		{
			Positions = b.Positions.ToArray(),
			Normals = b.Normals.ToArray(),
			Uvs = b.Uvs.ToArray(),
			Indices = b.Indices.ToArray(),
			Sections = [new UeMeshSection { MaterialIndex = 0, FirstIndex = 0, NumTriangles = b.Indices.Count / 3, MinVertexIndex = 0, MaxVertexIndex = Math.Max( 0, b.Positions.Count - 1 ), EnableCollision = true, CastShadow = true }],
			MaterialPackages = [null],
			BoundsMin = min,
			BoundsMax = max
		};
	}

	static Builder Cube()
	{
		var b = NewBuilder();
		const float h = 50f;
		Vector3 p( float x, float y, float z ) => new( x, y, z );
		// +X, -X, +Y, -Y, +Z, -Z
		Vector3 px = new( 1, 0, 0 ), nx = new( -1, 0, 0 ), py = new( 0, 1, 0 ), ny = new( 0, -1, 0 ), pz = new( 0, 0, 1 ), nz = new( 0, 0, -1 );
		b.Quad( p( h, -h, -h ), p( h, -h, h ), p( h, h, h ), p( h, h, -h ), px, px, px, px );
		b.Quad( p( -h, -h, h ), p( -h, -h, -h ), p( -h, h, -h ), p( -h, h, h ), nx, nx, nx, nx );
		b.Quad( p( -h, h, -h ), p( -h, h, h ), p( h, h, h ), p( h, h, -h ), py, py, py, py );
		b.Quad( p( -h, -h, h ), p( -h, -h, -h ), p( h, -h, -h ), p( h, -h, h ), ny, ny, ny, ny );
		b.Quad( p( -h, -h, h ), p( h, -h, h ), p( h, h, h ), p( -h, h, h ), pz, pz, pz, pz );
		b.Quad( p( -h, -h, -h ), p( -h, h, -h ), p( h, h, -h ), p( h, -h, -h ), nz, nz, nz, nz );
		return b;
	}

	static Builder Plane()
	{
		var b = NewBuilder();
		const float h = 50f;
		var up = new Vector3( 0, 0, 1 );
		b.Quad( new Vector3( -h, -h, 0 ), new Vector3( h, -h, 0 ), new Vector3( h, h, 0 ), new Vector3( -h, h, 0 ), up, up, up, up );
		return b;
	}

	static Builder Cylinder()
	{
		var b = NewBuilder();
		const int segments = 24;
		const float r = 50f, hz = 50f;
		for ( var i = 0; i < segments; i++ )
		{
			var a0 = i * MathF.PI * 2 / segments;
			var a1 = ( i + 1 ) * MathF.PI * 2 / segments;
			var n0 = new Vector3( MathF.Sin( a0 ), MathF.Cos( a0 ), 0 );
			var n1 = new Vector3( MathF.Sin( a1 ), MathF.Cos( a1 ), 0 );
			var p0 = n0 * r; var p1 = n1 * r;
			var top0 = p0.WithZ( hz ); var top1 = p1.WithZ( hz );
			var bot0 = p0.WithZ( -hz ); var bot1 = p1.WithZ( -hz );
			b.Quad( bot0, bot1, top1, top0, n0, n1, n1, n0 );
			var cTop = new Vector3( 0, 0, hz ); var cBot = new Vector3( 0, 0, -hz );
			var up = new Vector3( 0, 0, 1 ); var down = new Vector3( 0, 0, -1 );
			b.Triangle( cTop, top0, top1, up, up, up, new Vector2( 0.5f, 0.5f ), new Vector2( 0.5f + n0.x * 0.5f, 0.5f + n0.y * 0.5f ), new Vector2( 0.5f + n1.x * 0.5f, 0.5f + n1.y * 0.5f ) );
			b.Triangle( cBot, bot1, bot0, down, down, down, new Vector2( 0.5f, 0.5f ), new Vector2( 0.5f + n1.x * 0.5f, 0.5f + n1.y * 0.5f ), new Vector2( 0.5f + n0.x * 0.5f, 0.5f + n0.y * 0.5f ) );
		}
		return b;
	}

	static Builder Cone()
	{
		var b = NewBuilder();
		const int segments = 24;
		const float r = 50f, hz = 50f;
		var apex = new Vector3( 0, 0, hz );
		for ( var i = 0; i < segments; i++ )
		{
			var a0 = i * MathF.PI * 2 / segments;
			var a1 = ( i + 1 ) * MathF.PI * 2 / segments;
			var n0 = new Vector3( MathF.Sin( a0 ), MathF.Cos( a0 ), 0 );
			var n1 = new Vector3( MathF.Sin( a1 ), MathF.Cos( a1 ), 0 );
			var p0 = ( n0 * r ).WithZ( -hz );
			var p1 = ( n1 * r ).WithZ( -hz );
			var up = new Vector3( 0, 0, 1 ); var down = new Vector3( 0, 0, -1 );
			var sideN0 = ( n0 + up * 0.5f ).Normal;
			var sideN1 = ( n1 + up * 0.5f ).Normal;
			b.Triangle( p0, p1, apex, sideN0, sideN1, up, new Vector2( 0, 1 ), new Vector2( 1, 1 ), new Vector2( 0.5f, 0 ) );
			b.Triangle( new Vector3( 0, 0, -hz ), p1, p0, down, down, down, new Vector2( 0.5f, 0.5f ), new Vector2( 0.5f + n1.x * 0.5f, 0.5f + n1.y * 0.5f ), new Vector2( 0.5f + n0.x * 0.5f, 0.5f + n0.y * 0.5f ) );
		}
		return b;
	}

	static Builder Sphere()
	{
		var b = NewBuilder();
		const int lat = 12, lon = 24;
		const float r = 50f;
		for ( var iy = 0; iy < lat; iy++ )
		{
			var t0 = iy * MathF.PI / lat; var t1 = ( iy + 1 ) * MathF.PI / lat;
			for ( var ix = 0; ix < lon; ix++ )
			{
				var u0 = ix * MathF.PI * 2 / lon; var u1 = ( ix + 1 ) * MathF.PI * 2 / lon;
				Vector3 P( float t, float u ) => new( MathF.Sin( t ) * MathF.Cos( u ), MathF.Sin( t ) * MathF.Sin( u ), MathF.Cos( t ) );
				var n00 = P( t0, u0 ); var n01 = P( t0, u1 ); var n10 = P( t1, u0 ); var n11 = P( t1, u1 );
				var u00 = new Vector2( ix / (float)lon, 1f - iy / (float)lat );
				var u01 = new Vector2( ( ix + 1 ) / (float)lon, 1f - iy / (float)lat );
				var u10 = new Vector2( ix / (float)lon, 1f - ( iy + 1 ) / (float)lat );
				var u11 = new Vector2( ( ix + 1 ) / (float)lon, 1f - ( iy + 1 ) / (float)lat );
				if ( iy > 0 ) b.Triangle( n00 * r, n10 * r, n11 * r, n00, n10, n11, u00, u10, u11 );
				if ( iy < lat - 1 ) b.Triangle( n00 * r, n11 * r, n01 * r, n00, n11, n01, u00, u11, u01 );
			}
		}
		return b;
	}
}

using System;
using System.Collections.Generic;

namespace TheSims4.Resources;

/// <summary>Engine-ready mesh: converted positions/normals/tangents (Sims coords -> s&box
/// Source2 coords), V-flipped UVs, degenerate triangles removed. Conversion is the single
/// transform from python load_mesh (Rx +90deg: (x,y,z)->(x,-z,y), UV (u,1-v)) plus the
/// metre->inch scale for Source units. This is the one place to tune if bounds disagree.</summary>
public sealed class ConvertedMesh
{
	public required SimVector3[] Positions { get; init; }
	public required SimVector3[] Normals { get; init; }
	public required SimVector4[] Tangents { get; init; }
	public required SimVector2[] Uv1 { get; init; }
	public required SimVector2[] Uv2 { get; init; }
	public byte[] Colors { get; init; } = Array.Empty<byte>();
	public required int[] Indices { get; init; }
	public SimBounds Bounds { get; init; }
	public required DecodedMesh Source { get; init; }
	public MeshState? State { get; init; }
}

public static class Geometry
{
	public const float MetresToInches = 39.3701f;

	
	// Sims (Y-up metres) -> Source2 (Z-up inches): rotate +90deg about X (python load_mesh path), then metre->inch scale. Winding and normals transform consistently under proper rotation.
	public static SimVector3 ConvertPosition( SimVector3 p ) => new SimVector3( p.X, -p.Z, p.Y ) * MetresToInches;
	public static SimVector3 ConvertDirection( SimVector3 p ) => new( p.X, -p.Z, p.Y );
	public static SimVector4 ConvertTangent( SimVector4 t ) => new( t.X, -t.Z, t.Y, t.W );

	public static List<ConvertedMesh> ConvertMeshes( List<DecodedMesh> meshes )
	{
		var result = new List<ConvertedMesh>();
		foreach ( var mesh in meshes )
		{
			if ( mesh.IsShadow || mesh.UnsupportedReason != null || mesh.Positions.Length == 0 ) continue;
			// Material states are alternate configurations stored after the main index range;
			// the main range is the default configuration (python load_lod default / exporter).
			var converted = ConvertSlice( mesh, null );
			if ( converted != null ) result.Add( converted );
		}
		return result;
	}

	static ConvertedMesh? ConvertSlice( DecodedMesh mesh, MeshState? state )
	{
		int vertBase = state?.MinVertexIndex ?? 0;
		int vertCount = state?.VertexCount ?? mesh.Positions.Length;
		if ( vertCount <= 0 || vertBase < 0 || vertBase + vertCount > mesh.Positions.Length ) return null;

		// Indices live in the per-mesh IBUF: main range at mesh.StartIndex, then material-state
		// ranges at their own StartIndex offsets (python get_triangles seeks the same buffer).
		var sourceIndices = mesh.AllIndices.Length > 0 ? mesh.AllIndices : mesh.Indices;
		int triStart = state != null ? state.StartIndex : mesh.StartIndex;
		int triCount = state != null ? state.PrimitiveCount : mesh.Indices.Length / 3;
		if ( triStart < 0 || triStart + triCount * 3 > sourceIndices.Length ) return null;

		var positions = new SimVector3[vertCount];
		var normals = new SimVector3[vertCount];
		var tangents = new SimVector4[vertCount];
		var uv1 = new SimVector2[vertCount];
		var uv2 = new SimVector2[vertCount];
		byte[] colors = mesh.Colors.Length == mesh.Positions.Length * 4 ? new byte[vertCount * 4] : Array.Empty<byte>();
		for ( int i = 0; i < vertCount; i++ )
		{
			int src = vertBase + i;
			positions[i] = ConvertPosition( mesh.Positions[src] );
			normals[i] = ConvertDirection( mesh.Normals[src] );
			tangents[i] = ConvertTangent( mesh.Tangents.Length == mesh.Positions.Length ? mesh.Tangents[src] : default );
			uv1[i] = mesh.Uv1.Length == mesh.Positions.Length ? FlipV( mesh.Uv1[src] ) : default;
			uv2[i] = mesh.Uv2.Length == mesh.Positions.Length ? FlipV( mesh.Uv2[src] ) : default;
			if ( colors.Length > 0 ) Array.Copy( mesh.Colors, src * 4, colors, i * 4, 4 );
		}

		var indices = new List<int>( triCount * 3 );
		for ( int t = 0; t < triCount; t++ )
		{
			int a = sourceIndices[triStart + t * 3 + 0] - vertBase;
			int b = sourceIndices[triStart + t * 3 + 1] - vertBase;
			int c = sourceIndices[triStart + t * 3 + 2] - vertBase;
			if ( a == b || b == c || a == c ) continue; // python load_mesh skips degenerate faces
			if ( (uint)a >= (uint)vertCount || (uint)b >= (uint)vertCount || (uint)c >= (uint)vertCount ) continue;
			indices.Add( a ); indices.Add( b ); indices.Add( c );
		}
		if ( indices.Count == 0 ) return null;

		FixNormals( positions, normals, indices );
		FixTangents( normals, tangents );

		var min = new SimVector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new SimVector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var p in positions ) { min = SimVector3.Min( min, p ); max = SimVector3.Max( max, p ); }

		return new ConvertedMesh
		{
			Positions = positions,
			Normals = normals,
			Tangents = tangents,
			Uv1 = uv1,
			Uv2 = uv2,
			Colors = colors,
			Indices = indices.ToArray(),
			Bounds = new SimBounds( min, max ),
			Source = mesh,
			State = state,
		};
	}

	// No V flip: s\box samples textures top-down and Sims UVs already match that convention (the python V flip was Blender-specific). UVs pass through unchanged.
	static SimVector2 FlipV( SimVector2 uv ) => uv;

	static void FixNormals( SimVector3[] positions, SimVector3[] normals, List<int> indices )
	{
		bool anyZero = false;
		for ( int i = 0; i < normals.Length; i++ )
		{
			if ( normals[i].Length > 1e-6f ) normals[i] = normals[i].Normalized();
			else { anyZero = true; normals[i] = SimVector3.Zero; }
		}
		if ( !anyZero ) return;
		var accum = new SimVector3[normals.Length];
		for ( int t = 0; t + 2 < indices.Count; t += 3 )
		{
			var a = positions[indices[t]]; var b = positions[indices[t + 1]]; var c = positions[indices[t + 2]];
			var n = Cross( b - a, c - a );
			accum[indices[t]] += n; accum[indices[t + 1]] += n; accum[indices[t + 2]] += n;
		}
		for ( int i = 0; i < normals.Length; i++ )
			if ( normals[i].Length <= 1e-6f )
				normals[i] = accum[i].Length > 1e-12f ? accum[i].Normalized() : new SimVector3( 0, 0, 1 );
	}

	static void FixTangents( SimVector3[] normals, SimVector4[] tangents )
	{
		for ( int i = 0; i < tangents.Length; i++ )
		{
			var t = new SimVector3( tangents[i].X, tangents[i].Y, tangents[i].Z );
			if ( t.Length > 1e-6f )
			{
				// orthogonalize against normal, keep handedness sign
				var n = normals[i];
				t = ( t - n * Dot( n, t ) ).Normalized();
				if ( t.Length <= 1e-6f ) t = ArbitraryTangent( n );
				tangents[i] = new SimVector4( t.X, t.Y, t.Z, tangents[i].W >= 0f ? 1f : -1f );
			}
			else
			{
				var arb = ArbitraryTangent( normals[i] );
				tangents[i] = new SimVector4( arb.X, arb.Y, arb.Z, 1f );
			}
		}
	}

	static SimVector3 ArbitraryTangent( SimVector3 n )
	{
		var a = MathF.Abs( n.Z ) < 0.9f ? new SimVector3( 0, 0, 1 ) : new SimVector3( 1, 0, 0 );
		return Cross( n, a ).Normalized();
	}

	static float Dot( SimVector3 a, SimVector3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	static SimVector3 Cross( SimVector3 a, SimVector3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );
}

using System.Numerics;

namespace Unity;

/// <summary>
/// Turns flat decal quads into unlit overlays pushed slightly off the surface. Unlike projected
/// decal volumes, this keeps the original mesh shape and UVs and cannot bleed onto nearby objects.
/// </summary>
internal static class DecalBuilder
{
	readonly record struct Key( Material Material, string Path );
	static readonly Dictionary<Key, Material> overlays = [];
	// World units are inches; a tenth of an inch is enough to win the depth test without visibly floating.
	const float Push = 0.1f;

	public static bool TryCreateOverlay( string path, MeshData mesh, int surface, Matrix4x4 matrix, Material material, out Material overlay )
	{
		overlay = null;
		if ( material is null || surface < 0 || surface >= mesh.SubMeshes.Length || !IsCandidate( path, material ) ) return false;
		if ( !IsPlanar( mesh, surface, matrix ) ) return false;
		var key = new Key( material, path );
		if ( !overlays.TryGetValue( key, out overlay ) )
		{
			overlay = material.CreateCopy( $"{material.Name} [decal overlay]" );
			overlay.Set( "g_bUnlit", true );
			overlay.Set( "g_flDecalOffset", Push );
			overlays[key] = overlay;
		}
		return true;
	}

	static bool IsCandidate( string path, Material material )
	{
		if ( material.GetTexture( "g_tColor" ) is null ) return false;
		var name = string.IsNullOrEmpty( path ) ? material.Name : path[(path.LastIndexOf( '/' ) + 1)..];
		if ( !name.Contains( "decal", StringComparison.OrdinalIgnoreCase ) && !name.Contains( "splatter", StringComparison.OrdinalIgnoreCase ) ) return false;
		return material.GetFeature( "F_TRANSLUCENT" ) != 0 || material.GetFeature( "F_ALPHA_TEST" ) != 0;
	}

	static bool IsPlanar( MeshData mesh, int surface, Matrix4x4 matrix )
	{
		var vertices = Geometry.Vertices( mesh, mesh.SubMeshes[surface], matrix );
		if ( vertices.Length < 3 ) return false;
		var average = Vector3.Zero;
		var normalSum = Vector3.Zero;
		foreach ( var v in vertices )
		{
			average += v.Position;
			if ( v.Normal.LengthSquared > 0.25f ) normalSum += v.Normal.Normal;
		}
		average /= vertices.Length;
		var axis = normalSum.LengthSquared > 0.25f ? normalSum.Normal : PlaneNormal( vertices, average );
		if ( axis.LengthSquared < 0.5f ) return false;

		float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
		float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
		float thickness = 0;
		foreach ( var v in vertices )
		{
			var p = v.Position;
			thickness = MathF.Max( thickness, MathF.Abs( Vector3.Dot( p - average, axis ) ) );
			minX = MathF.Min( minX, p.x ); maxX = MathF.Max( maxX, p.x );
			minY = MathF.Min( minY, p.y ); maxY = MathF.Max( maxY, p.y );
			minZ = MathF.Min( minZ, p.z ); maxZ = MathF.Max( maxZ, p.z );
		}
		float maxExtent = MathF.Max( maxX - minX, MathF.Max( maxY - minY, maxZ - minZ ) );
		// Flat decals are coplanar; curved or solid geometry using a decal material stays a regular mesh.
		return maxExtent >= 0.05f && thickness <= MathF.Max( 0.04f, maxExtent * 0.01f );
	}

	static Vector3 PlaneNormal( Vertex[] vertices, Vector3 average )
	{
		var normal = Vector3.Zero;
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var a = vertices[i].Position - average;
			var b = vertices[(i + 1) % vertices.Length].Position - average;
			normal += Vector3.Cross( a, b );
		}
		return normal.LengthSquared > 1e-6f ? normal.Normal : default;
	}
}

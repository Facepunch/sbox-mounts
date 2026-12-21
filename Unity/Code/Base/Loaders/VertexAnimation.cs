using System.Buffers.Binary;
using System.Numerics;

namespace Unity;

/// <summary>
/// SideFX Labs' soft body vertex animation (VAT 3): a column per vertex by its second uv set, a row per frame. That uv
/// set goes in the vertex colour, and the textures are turned to world space for each renderer.
/// </summary>
internal static class VertexAnimation
{
	public static bool Is( MaterialData data ) => data.Floats.ContainsKey( "_frameCount" )
		&& !data.Texture( "_posTexture" ).IsNull && !data.Texture( "_rotTexture" ).IsNull;

	/// <summary>Packs each vertex's second uv into its colour: u in red and green, v in blue and alpha.</summary>
	public static void PackLookups( MeshData mesh, MeshData.SubMesh part, Vertex[] vertices )
	{
		if ( mesh.SecondTexCoords is null ) return;
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var uv = mesh.SecondTexCoords[part.FirstVertex + i];
			int u = (int)MathF.Round( Math.Clamp( uv.x, 0, 1 ) * 65535 ), v = (int)MathF.Round( Math.Clamp( uv.y, 0, 1 ) * 65535 );
			vertices[i].Color = new Color32( (byte)(u >> 8), (byte)u, (byte)(v >> 8), (byte)v );
		}
	}

	/// <summary>A copy of the renderer's material with its offsets (inches) and normals in world space, placed by <paramref name="matrix"/>.</summary>
	public static Material Place( UnityData game, MaterialData data, Material material, Matrix4x4 matrix, string name )
	{
		TextureData positions, rotations;
		try { (positions, rotations) = (new TextureData( game, data.Texture( "_posTexture" ) ), new TextureData( game, data.Texture( "_rotTexture" ) )); }
		catch ( InvalidDataException ) { return material; }
		if ( positions.Format != ImageFormat.RGBA16161616F || rotations.Format != ImageFormat.RGBA16161616F
			|| positions.Width != rotations.Width || positions.Height != rotations.Height ) return material;

		// Labs keeps flags in the bounds' decimals: the textures hold raw values when the tenths of the largest z are half
		// or more, else positions are spread across the bounds and rotations across -1 to 1.
		var min = new Vector3( data.Float( "_boundMinX" ), data.Float( "_boundMinY" ), data.Float( "_boundMinZ" ) );
		var max = new Vector3( data.Float( "_boundMaxX" ), data.Float( "_boundMaxY" ), data.Float( "_boundMaxZ" ) );
		float tenths = max.z * 10;
		bool raw = tenths - MathF.Floor( tenths ) >= 0.5f;

		var normals = Geometry.NormalMatrix( matrix );
		int count = positions.Width * positions.Height;
		var offsets = new byte[count * 8];
		var turned = new byte[count * 8];
		for ( int i = 0; i < count; i++ )
		{
			var p = Read( positions.Pixels, i );
			var q = Read( rotations.Pixels, i );
			var offset = raw ? new Vector3( p.x, p.y, p.z ) : min + (max - min) * new Vector3( p.x, p.y, p.z );
			if ( !raw ) q = (q - 0.5f) * 2;
			var o = Space.Position( offset );
			var world = System.Numerics.Vector3.TransformNormal( new( o.x, o.y, o.z ), matrix );
			Write( offsets, i, new Vector3( world.X, world.Y, world.Z ) );
			Write( turned, i, Geometry.Direction( normals, Space.Direction( Turn( q, new Vector3( 0, 1, 0 ) ) ) ) );
		}

		Texture Create( byte[] pixels, string kind ) => Texture.Create( positions.Width, positions.Height, ImageFormat.RGBA16161616F )
			.WithName( $"{name} {kind}" ).WithStaticUsage().WithData( pixels ).Finish();
		var copy = material.CreateCopy( $"{material.Name} {name}" );
		copy.Set( "g_bVat", true );
		copy.Set( "g_tVatOffset", Create( offsets, "offsets" ) );
		copy.Set( "g_tVatNormal", Create( turned, "normals" ) );
		float frames = data.Float( "_frameCount", 1 );
		copy.Set( "g_vVatFrames", new Vector4( frames, data.Float( "_houdiniFPS", 24 ) / (frames - 0.01f) * data.Float( "_playbackSpeed", 1 ),
			data.Float( "_gameTimeAtFirstFrame" ), data.Float( "_B_autoPlayback", 1 ) != 0 ? -1 : MathF.Floor( data.Float( "_displayFrame", 1 ) ) ) );
		copy.Set( "g_bVatInterpolate", data.Float( "_B_interpolate", 1 ) != 0 );
		return copy;
	}

	static Vector4 Read( byte[] pixels, int i )
	{
		float Half( int c ) => (float)BinaryPrimitives.ReadHalfLittleEndian( pixels.AsSpan( i * 8 + c * 2 ) );
		return new( Half( 0 ), Half( 1 ), Half( 2 ), Half( 3 ) );
	}

	static void Write( byte[] pixels, int i, Vector3 v )
	{
		BinaryPrimitives.WriteHalfLittleEndian( pixels.AsSpan( i * 8 ), (Half)v.x );
		BinaryPrimitives.WriteHalfLittleEndian( pixels.AsSpan( i * 8 + 2 ), (Half)v.y );
		BinaryPrimitives.WriteHalfLittleEndian( pixels.AsSpan( i * 8 + 4 ), (Half)v.z );
		BinaryPrimitives.WriteHalfLittleEndian( pixels.AsSpan( i * 8 + 6 ), (Half)1 );
	}

	/// <summary>Turns <paramref name="v"/> by the quaternion (x, y, z, w), as Labs does: v + 2 q × (q × v + w v).</summary>
	static Vector3 Turn( Vector4 q, Vector3 v )
	{
		var axis = new Vector3( q.x, q.y, q.z );
		return v + 2 * Vector3.Cross( axis, Vector3.Cross( axis, v ) + q.w * v );
	}
}

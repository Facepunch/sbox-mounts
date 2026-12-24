using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>
/// The game's sky for the engine's sky pass (shaders/crazytaxi/crazytaxi_sky.shader). The game draws two models of common
/// polDC0 around the camera every frame (FUN_004DC580: translated to the camera, scaled by 2, before the world and without
/// depth, so everything draws over them): the dome solla, opaque, and the horizon ring enkei4, translucent, which the
/// PowerVR puts over it (archive offsets 0x161730 and 0x157B70, polDC0 starting at 0x85000). The material hands the shader their triangles, textures,
/// colours and texture addressing; the shader casts each view ray against them, so the sky is what the game draws.
/// </summary>
/// <param name="horizon">Whether it has the ring: the cities do, Crazy Box has the dome alone.</param>
sealed class SkyMaterialLoader( bool horizon ) : ResourceLoader<CrazyTaxiMount>
{
	public const int DomeOffset = 0x161730 - 0x85000;
	public const int RingOffset = 0x157B70 - 0x85000;
	const string Shader = "shaders/crazytaxi/crazytaxi_sky.shader";

	protected override object Load()
	{
		var pol = Host.PolFile( 0 );
		var dome = DcModel.Read( pol, DomeOffset ).Meshes;
		var ring = DcModel.Read( pol, RingOffset ).Meshes;
		if ( dome.Count != 1 || ring.Count != 1 ) throw new InvalidDataException( "The sky models aren't one draw each" );

		var tris = horizon ? dome[0].Triangles.Concat( ring[0].Triangles ).ToList() : dome[0].Triangles.ToList();
		var data = new float[tris.Count * 5 * 4];
		for ( int t = 0; t < tris.Count; t++ )
		{
			var (a, b, c, _) = tris[t];
			int o = t * 20;
			Put( data, o, a.Position ); Put( data, o + 4, b.Position ); Put( data, o + 8, c.Position );
			data[o + 12] = a.Uv.x; data[o + 13] = a.Uv.y; data[o + 14] = b.Uv.x; data[o + 15] = b.Uv.y;
			data[o + 16] = c.Uv.x; data[o + 17] = c.Uv.y;
		}
		var bytes = new byte[data.Length * 4];
		Buffer.BlockCopy( data, 0, bytes, 0, bytes.Length );
		var trisTexture = Texture.Create( 5, tris.Count, ImageFormat.RGBA32323232F ).WithName( $"{Path}/triangles" ).WithData( bytes ).Finish();

		var material = Material.Create( Path, Shader, false );
		material.Set( "g_tTris", trisTexture );
		material.Set( "g_flTriCount", (float)tris.Count );
		material.Set( "g_flDomeTris", (float)dome[0].Triangles.Count );
		SetLayer( material, "Dome", dome[0] );
		SetLayer( material, "Ring", ring[0] );
		return material;
	}

	void SetLayer( Material material, string name, DcMesh mesh )
	{
		material.Set( $"g_t{name}", mesh.Textured ? Texture.Load( Host.FullPath( CrazyTaxiMount.TexturePath( TextureSet.Common, mesh.Texture ), "vtex" ) ) : Texture.White );
		material.Set( $"g_v{name}Tint", new Vector4( mesh.Colors[2], mesh.Colors[3], mesh.Colors[4], mesh.ListType == 0 ? 1 : mesh.Colors[1] ) );
		var size = mesh.Textured ? Host.Decoded( TextureSet.Common, mesh.Texture ) : null;
		material.Set( $"g_v{name}Size", size is null ? Vector2.One : new Vector2( size.Width, size.Height ) );
		material.Set( $"g_v{name}UvMode", new Vector4( mesh.FlipU ? 1 : 0, mesh.FlipV ? 1 : 0, mesh.ClampU ? 1 : 0, mesh.ClampV ? 1 : 0 ) );
	}

	static void Put( float[] data, int o, Vector3 v ) { data[o] = v.x; data[o + 1] = v.y; data[o + 2] = v.z; data[o + 3] = 1; }
}

using Sandbox;
using System;

namespace SourceEngine2;

/// <summary>Older VR materials select their texture packing by binding different sampler names.</summary>
public abstract class VrMount : GameMount
{
	protected override Material LoadMaterial( string path, byte[] bytes, Func<string, Texture> resolveTexture )
	{
		string authored = null;
		var material = Material.FromVmat( path, bytes, shader =>
		{
			authored = shader;
			return shader is "vr_standard.vfx" or "vr_simple.vfx" or "vr_unlit.vfx"
				? "shaders/vr/surface.shader" : ResolveShader( shader );
		}, resolveTexture );

		if ( material is null || authored is not ("vr_standard.vfx" or "vr_simple.vfx" or "vr_unlit.vfx") ) return material;

		// Color carries opacity. Color1 carries reflectance. Color2 supplies RGB alone.
		if ( material.GetTexture( "g_tColor" ) is null )
		{
			var reflectance = material.GetTexture( "g_tColor1" );
			if ( (reflectance ?? material.GetTexture( "g_tColor2" )) is { } color )
				material.Set( "g_tColor", color );
			material.SetFeature( "F_COLOR_REFLECTANCE", reflectance is null ? 0 : 1 );
		}

		if ( material.GetTexture( "g_tNormal2" ) is { } normal )
		{
			material.Set( "g_tNormal", normal );
			material.SetFeature( "F_SEPARATE_GLOSS", 1 );
		}
		material.SetFeature( "F_HAS_NORMAL", material.GetTexture( "g_tNormal" ) is null ? 0 : 1 );
		material.SetFeature( "F_HAS_OCCLUSION", material.GetTexture( "g_tAmbientOcclusion" ) is null ? 0 : 1 );
		if ( authored == "vr_unlit.vfx" ) material.SetFeature( "F_UNLIT", 1 );
		return material;
	}
}

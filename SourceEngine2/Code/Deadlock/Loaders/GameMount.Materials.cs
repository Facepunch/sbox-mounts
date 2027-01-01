using Sandbox;

namespace SourceEngine2.Deadlock;

sealed partial class GameMount
{
	internal override string[] GetMaterialFallbacks( string modelPath, string path )
		=> path == "models/props_gameplay/shop/maya/models/props_gameplay/shop/maya/models/props_gameplay/shop/maya/models/props_gameplay/shop/materials/shop_sign.vmat"
			? ["models/props_gameplay/shop/materials/shop_sign.vmat"] : [];

	internal override void ConfigureMaterial( Material material, string shader )
	{
		// A runtime material has no compiled shader flags. Veils and glass read the scene behind them.
		bool refracts = shader == "cosmic_veil.vfx" || material.GetFeature( "F_GLASS" ) != 0;
		if ( refracts ) material.Attributes.Set( "bWantsFBCopyTexture", 1 );
		if ( refracts || material.GetFeature( "F_TRANSLUCENT" ) != 0 || material.GetFeature( "F_ADDITIVE_BLEND" ) != 0 )
			material.Attributes.Set( "translucent", 1 );

		// Contrast pivots around the average stored in each color texture.
		void BindAverage( string texture, string parameter )
		{
			if ( material.GetTexture( texture )?.AverageColor is { } average )
				material.Set( parameter, average );
		}

		switch ( shader )
		{
			case "pbr.vfx":
				BindAverage( "g_tColor", "AverageColor" );
				break;
			case "environment_parallax_layered.vfx":
				BindAverage( "g_tColor", "AverageColor1" );
				BindAverage( "g_tColor2", "AverageColor2" );
				BindAverage( "g_tColor3", "AverageColor3" );
				break;
			case "environment_layer.vfx" or "environment_blend.vfx":
				BindAverage( "g_tColor1", "AverageColor1" );
				BindAverage( "g_tColor2", "AverageColor2" );
				BindAverage( "g_tColor3", "AverageColor3" );
				break;
		}
	}

	internal override string ResolveShader( string shader ) => shader switch
	{
		"environment_parallax_layered.vfx" => "shaders/deadlock/environment_parallax_layered.shader",
		"environment_simple.vfx" => "shaders/deadlock/environment_simple.shader",
		"citadel_overlay.vfx" => "shaders/deadlock/overlay.shader",
		"environment_layer.vfx" => "shaders/deadlock/environment_layer.shader",
		"environment_blend.vfx" => "shaders/deadlock/environment_blend.shader",
		"cosmic_veil.vfx" => "shaders/deadlock/cosmic_veil.shader",
		"pbr.vfx" => "shaders/deadlock/pbr.shader",
		"black_unlit.vfx" or "black.vfx" => "shaders/cs2/black_unlit.shader",
		_ => base.ResolveShader( shader )
	};
}

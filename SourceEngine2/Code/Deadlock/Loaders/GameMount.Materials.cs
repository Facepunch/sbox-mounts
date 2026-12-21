namespace SourceEngine2.Deadlock;

sealed partial class GameMount
{
	internal override string[] GetMaterialFallbacks( string modelPath, string path )
		=> path == "models/props_gameplay/shop/maya/models/props_gameplay/shop/maya/models/props_gameplay/shop/maya/models/props_gameplay/shop/materials/shop_sign.vmat"
			? ["models/props_gameplay/shop/materials/shop_sign.vmat"] : [];

	internal override string ResolveShader( string shader ) => shader switch
	{
		"environment_parallax_layered.vfx" => "shaders/deadlock/environment_parallax_layered.shader",
		"environment_simple.vfx" => "shaders/deadlock/environment_simple.shader",
		"citadel_overlay.vfx" => "shaders/deadlock/overlay.shader",
		"environment_layer.vfx" or "environment_blend.vfx" => "shaders/deadlock/environment_layer.shader",
		"pbr.vfx" => "shaders/deadlock/pbr.shader",
		"black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		_ => base.ResolveShader( shader )
	};
}

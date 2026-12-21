using Sandbox;

namespace SourceEngine2.HalfLifeAlyx;

sealed partial class GameMount
{
	internal override string ResolveShader( string shader ) => shader switch
	{
		"vr_parallax_occlusion.vfx" => "shaders/hlvr/parallax_occlusion.shader",
		"vr_static_overlay.vfx" => "shaders/static_overlay.shader",
		_ => base.ResolveShader( shader )
	};

	internal override void ConfigureMaterial( Material material, string shader )
	{
		if ( shader is not ("vr_standard.vfx" or "vr_complex.vfx") ) return;

		var foliage = material.GetFeature( "F_FOLIAGE_ANIMATION" );
		if ( foliage is 1 or 3 )
			material.Shader = Shader.Load( "shaders/hlvr/branch.shader" );
		else if ( foliage == 4 || (foliage == 0 && material.GetFeature( "F_FOLIAGE_UV_ANIMATION" ) != 0) )
			material.Shader = Shader.Load( "shaders/hlvr/frond.shader" );
		else if ( material.GetFeature( "F_TEXTURE_ANIMATION" ) != 0 )
			material.Shader = Shader.Load( "shaders/cs2/complex_surface.shader" );
	}

	internal override string[] GetMaterialFallbacks( string modelPath, string path )
		=> path == "models/personal/bens/vr_controller.vmat"
			? ["aperture/models/materials/vr_controller.vmat"] : [];
}

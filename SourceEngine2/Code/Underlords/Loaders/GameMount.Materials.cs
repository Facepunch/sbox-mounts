using Sandbox;

namespace SourceEngine2.Underlords;

sealed partial class GameMount
{
	internal override string ResolveShader( string shader ) => shader == "global_lit_underlord_fx.vfx"
		? "shaders/underlords/global_lit_fx.shader"
		: base.ResolveShader( shader );

	internal override void ConfigureMaterial( Material material, string shader )
	{
		// Underlords reuses Dota's AO switch for a world-space height gradient.
		if ( shader == "global_lit_simple.vfx" && material.GetFeature( "F_AO_MAP" ) != 0 )
		{
			material.SetFeature( "F_AO_MAP", 0 );
			material.SetFeature( "F_HEIGHT_GRADIENT", 1 );
			return;
		}

		// The Underlords terrain shader has no parallax mask, even on materials
		// that retained Dota's layer flags.
		if ( shader == "multiblend.vfx" )
		{
			for ( int layer = 0; layer < 4; layer++ )
			{
				var feature = $"F_PARALLAX_MAP_ON_{layer}";
				if ( material.GetFeature( feature ) != 0 ) material.SetFeature( feature, 0 );
			}
			return;
		}

		if ( shader != "hero_underlords.vfx" ) return;

		// Underlords binds the packed masks without Dota's feature switches.
		material.SetFeature( "F_MASKS_1", material.GetTexture( "Masks1" ) != null ? 1 : 0 );
		material.SetFeature( "F_MASKS_2", material.GetTexture( "Masks2" ) != null ? 1 : 0 );
		// Its diffuse warp has no 2D lookup texture for the Dota shader to sample.
		material.SetFeature( "F_DIFFUSE_WARP", 0 );
	}
}

using Sandbox;
using SourceEngine2;
using System;

namespace CounterStrike2;

public sealed class Mount : GameMount
{
	public override string Ident => "cs2";
	public override string Title => "Counter-Strike 2";
	public override long? SteamAppId => 730;
	protected override string PackagePath => "game/csgo/pak01_dir.vpk";

	protected override Material LoadMaterial( string path, byte[] bytes, Func<string, Texture> resolveTexture )
	{
		var material = base.LoadMaterial( path, bytes, resolveTexture );
		if ( material?.ShaderName != "shaders/cs2/vertexlit_generic.shader" ) return material;

		var mode = material.GetFeature( "F_DETAIL_TEXTURE" );
		if ( mode == 0 ) return material;

		// Mode 4 combines overlay color (2) and detail normals (3).
		if ( mode is 1 or 2 or 4 && material.GetTexture( "g_tDetail" ) is null )
			mode = mode == 4 ? 3 : 0;
		if ( mode is 3 or 4 && material.GetTexture( "g_tNormalDetail" ) is null )
			mode = mode == 4 ? 2 : 0;
		material.SetFeature( "F_DETAIL_TEXTURE", mode );
		return material;
	}

	protected override string ResolveShader( string shader ) => shader switch
	{
		"csgo_black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		"csgo_unlitgeneric.vfx" => "shaders/cs2/unlit_generic.shader",
		"csgo_character.vfx" => "shaders/cs2/character.shader",
		"csgo_weapon.vfx" => "shaders/cs2/weapon.shader",
		"csgo_weapon_sticker.vfx" => "shaders/cs2/weapon_sticker.shader",
		"csgo_simple_liquid.vfx" => "shaders/cs2/simple_liquid.shader",
		"csgo_simple.vfx" => "shaders/cs2/simple_surface.shader",
		"simple.vfx" => "shaders/simple.shader",
		"csgo_complex.vfx" => "shaders/cs2/complex_surface.shader",
		"csgo_environment.vfx" => "shaders/cs2/environment.shader",
		"csgo_environment_blend.vfx" => "shaders/cs2/environment_blend.shader",
		"csgo_effects.vfx" => "shaders/cs2/effects.shader",
		"csgo_foliage.vfx" => "shaders/cs2/foliage.shader",
		"csgo_glass.vfx" => "shaders/cs2/glass.shader",
		"csgo_static_overlay.vfx" => "shaders/cs2/static_overlay.shader",
		"sky.vfx" => "shaders/sky.shader",
		"csgo_simple_3layer_parallax.vfx" => "shaders/cs2/simple_3layer_parallax.shader",
		"csgo_simple_2way_blend.vfx" => "shaders/cs2/simple_2way_blend.shader",
		"csgo_vertexlitgeneric.vfx" => "shaders/cs2/vertexlit_generic.shader",
		"csgo_lightmappedgeneric.vfx" => "shaders/cs2/lightmapped_generic.shader",
		"generic.vfx" => "shaders/source2/generic_surface.shader",
		_ => "shaders/standard.shader"
	};
}

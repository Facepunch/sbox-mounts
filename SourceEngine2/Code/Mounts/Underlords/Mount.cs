using Sandbox;
using SourceEngine2;

namespace Underlords;

sealed class Mount : GameMount
{
	public override string Ident => "underlords";
	public override string Title => "Dota Underlords";
	public override long? SteamAppId => 1046930;
	protected override string ContentPath => "game/dac/pak01_dir.vpk";

	protected override string ResolveShader( string shader ) => shader == "global_lit_underlord_fx.vfx"
		? "shaders/underlords/global_lit_fx.shader"
		: base.ResolveShader( shader );

	protected override void ConfigureMaterial( Material material, string shader )
	{
		if ( shader != "hero_underlords.vfx" ) return;

		// Underlords binds the packed masks without Dota's feature switches.
		material.SetFeature( "F_MASKS_1", material.GetTexture( "Masks1" ) != null ? 1 : 0 );
		material.SetFeature( "F_MASKS_2", material.GetTexture( "Masks2" ) != null ? 1 : 0 );
		// Its diffuse warp has no 2D lookup texture for the Dota shader to sample.
		material.SetFeature( "F_DIFFUSE_WARP", 0 );
	}
}

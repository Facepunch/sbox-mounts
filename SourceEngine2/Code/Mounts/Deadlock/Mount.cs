using SourceEngine2;

namespace Deadlock;

public sealed class Mount : GameMount
{
	public override string Ident => "deadlock";
	public override string Title => "Deadlock";
	public override long? SteamAppId => 1422450;
	protected override string ContentPath => "game/citadel/pak01_dir.vpk";

	protected override string FindMaterial( string modelPath, string path )
		=> base.FindMaterial( modelPath, path ) ?? (path == "models/props_gameplay/shop/maya/models/props_gameplay/shop/maya/models/props_gameplay/shop/maya/models/props_gameplay/shop/materials/shop_sign.vmat"
			? FindDependency( "models/props_gameplay/shop/materials/shop_sign.vmat" ) : null);

	protected override string ResolveShader( string shader ) => shader switch
	{
		"environment_layer.vfx" => "shaders/deadlock/environment_layer.shader",
		"pbr.vfx" => "shaders/deadlock/pbr.shader",
		"black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		_ => base.ResolveShader( shader )
	};
}

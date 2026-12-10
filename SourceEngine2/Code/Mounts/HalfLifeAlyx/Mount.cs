using SourceEngine2;

namespace HalfLifeAlyx;

public sealed class Mount : GameMount
{
	public override string Ident => "hlalyx";
	public override string Title => "Half-Life: Alyx";
	public override long? SteamAppId => 546560;
	protected override string ContentPath => "game/hlvr/pak01_dir.vpk";

	protected override string FindMaterial( string modelPath, string path )
		=> base.FindMaterial( modelPath, path ) ?? (path == "models/personal/bens/vr_controller.vmat"
			? FindDependency( "aperture/models/materials/vr_controller.vmat" ) : null);
}

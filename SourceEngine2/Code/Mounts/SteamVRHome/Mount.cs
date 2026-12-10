using SourceEngine2;

namespace SteamVRHome;

public sealed class Mount : GameMount
{
	public override string Ident => "steamvrhome";
	public override string Title => "SteamVR Home";
	public override long? SteamAppId => 250820;
	protected override string ContentPath => "tools/steamvr_environments/game/steamtours_addons/steamvr_home/pak01_dir.vpk";
	protected override string[] DependencyArchives => ["tools/steamvr_environments/game/steamtours/pak01_dir.vpk", "tools/steamvr_environments/game/core/pak01_dir.vpk"];
}

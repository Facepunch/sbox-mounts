using SourceEngine2;

namespace Deadlock;

public sealed class Mount : GameMount
{
	public override string Ident => "deadlock";
	public override string Title => "Deadlock";
	public override long? SteamAppId => 1422450;
	protected override string ContentPath => "game/citadel/pak01_dir.vpk";
}

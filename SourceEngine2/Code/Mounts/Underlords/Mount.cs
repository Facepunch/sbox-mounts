using SourceEngine2;

namespace Underlords;

public sealed class Mount : GameMount
{
	public override string Ident => "underlords";
	public override string Title => "Dota Underlords";
	public override long? SteamAppId => 1046930;
	protected override string ContentPath => "game/dac/pak01_dir.vpk";
}

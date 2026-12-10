using SourceEngine2;

namespace HalfLifeAlyx;

public sealed class Mount : GameMount
{
	public override string Ident => "hlalyx";
	public override string Title => "Half-Life: Alyx";
	public override long? SteamAppId => 546560;
	protected override string ContentPath => "game/hlvr/pak01_dir.vpk";
}

using SourceEngine2;

namespace ApertureDeskJob;

public sealed class Mount : GameMount
{
	public override string Ident => "deskjob";
	public override string Title => "Aperture Desk Job";
	public override long? SteamAppId => 1902490;
	protected override string ContentPath => "game/steampal/pak01_dir.vpk";
}

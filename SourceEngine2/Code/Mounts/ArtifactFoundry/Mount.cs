using SourceEngine2;

namespace ArtifactFoundry;

public sealed class Mount : GameMount
{
	public override string Ident => "artifactfoundry";
	public override string Title => "Artifact Foundry";
	public override long? SteamAppId => 1269260;
	protected override string ContentPath => "game/dcg/pak01_dir.vpk";
}

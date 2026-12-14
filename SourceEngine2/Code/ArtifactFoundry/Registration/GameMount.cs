namespace SourceEngine2.ArtifactFoundry;

sealed class GameMount : Base.GameMount
{
	public override string Ident => "artifactfoundry";
	public override string Title => "Artifact Foundry";
	public override long? SteamAppId => 1269260;
	protected override string ContentPath => "game/dcg/pak01_dir.vpk";

	internal override string ResolveShader( string shader ) => shader == "glass.vfx" ? "shaders/artifact/glass.shader" : base.ResolveShader( shader );

	internal override bool IncludeMap( string name ) => name is "artifact_board" or "dcg_world" or "dcg_single_lane_world";
}

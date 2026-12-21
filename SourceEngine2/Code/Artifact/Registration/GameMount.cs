namespace SourceEngine2.Artifact;

sealed class GameMount : Base.GameMount
{
	public override string Ident => "artifact";
	public override string Title => "Artifact Classic";
	public override long? SteamAppId => 583950;
	protected override string ContentPath => "game/dcg/pak01_dir.vpk";

	internal override bool IncludeMap( string name ) => name == "dcg_world";
}

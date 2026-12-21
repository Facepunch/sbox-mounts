namespace SourceEngine2.Underlords;

sealed partial class GameMount : Base.GameMount
{
	public override string Ident => "underlords";
	public override string Title => "Dota Underlords";
	public override long? SteamAppId => 1046930;
	protected override string ContentPath => "game/dac/pak01_dir.vpk";

	internal override bool IncludeMap( string name ) => name.StartsWith( "dac" ) && name is not ("dac_bc_underlord" or "dac_test" or "dac_dev");
}

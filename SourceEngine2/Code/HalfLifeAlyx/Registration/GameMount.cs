namespace SourceEngine2.HalfLifeAlyx;

sealed partial class GameMount : Base.GameMount
{
	public override string Ident => "hlalyx";
	public override string Title => "Half-Life: Alyx";
	public override long? SteamAppId => 546560;
	protected override string ContentPath => "game/hlvr/pak01_dir.vpk";

	internal override bool IncludeMap( string name ) => name != "startup" && !name.EndsWith( "_commentary" );
}

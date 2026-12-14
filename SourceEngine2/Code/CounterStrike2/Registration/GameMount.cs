namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount : Base.GameMount
{
	public override string Ident => "cs2";
	public override string Title => "Counter-Strike 2";
	public override long? SteamAppId => 730;
	protected override string ContentPath => "game/csgo/pak01_dir.vpk";

	internal override bool IncludeMap( string name ) => !name.EndsWith( "_vanity" ) && !name.StartsWith( "workshop_preview_" )
		&& name is not ("graphics_settings" or "lobby_mapveto");

	internal override string GetMapDependencyArchive( string name, string worldFolder ) => $"game/csgo_community_addons/{name}/{name}_dir.vpk";
}

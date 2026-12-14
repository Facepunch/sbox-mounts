namespace SourceEngine2.Dota2;

sealed partial class GameMount : Base.GameMount
{
	public override string Ident => "dota2";
	public override string Title => "Dota 2";
	public override long? SteamAppId => 570;
	protected override string ContentPath => "game/dota/pak01_dir.vpk";

	internal override bool IncludeMap( string name ) => name.StartsWith( "dota" ) && name is not ("dota_loadout" or "dota_sfm");

	// Terrain variants replace the world nodes but share the base map's collision.
	internal override string GetMapDependencyArchive( string name, string worldFolder ) =>
		name != "dota" && worldFolder == "maps/dota" ? "game/dota/maps/dota.vpk" : null;
}

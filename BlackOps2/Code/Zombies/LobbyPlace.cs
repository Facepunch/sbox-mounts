namespace BlackOps2;

/// <summary>Somewhere to play, as the menu of the game has it. All of its words come from the game itself, in the player's language.</summary>
/// <param name="Map">See <see cref="MapKind.Id"/>.</param>
/// <param name="Region">Places in the same region share a spot on the globe.</param>
/// <param name="Name">The game's names for its texts.</param>
/// <param name="Sign">The picture on the globe.</param>
/// <param name="View">What it looks like there.</param>
sealed record LobbyPlace( string Map, string Region, string Mode, string Name, string About, string Sign, string View, float Latitude, float Longitude )
{
	const string GreenRun = "ZMUI_TRANSIT_CAPS";

	public static LobbyPlace[] All =>
	[
		Green( "zm_transit", "ZMUI_ZCLASSIC_CAPS", "ZMUI_ZCLASSIC_CAPS", "ZMUI_CLASSIC_DESC_TRANSIT", "menu_zm_transit_zclassic_transit" ),
		Green( "zm_station", "ZMUI_STANDARD_CAPS", "ZMUI_TRANSIT_STARTLOC_CAPS", "ZMUI_STANDARD_DESC_TRANSIT", "menu_zm_transit_zsurvival_transit" ),
		Green( "zm_town", "ZMUI_STANDARD_CAPS", "ZMUI_TOWN_CAPS", "ZMUI_STANDARD_DESC_TOWN", "menu_zm_transit_zsurvival_town" ),
		Green( "zm_farm", "ZMUI_STANDARD_CAPS", "ZMUI_FARM_CAPS", "ZMUI_STANDARD_DESC_FARM", "menu_zm_transit_zsurvival_farm" ),
		new( "zm_nuked", "ZMUI_NUKED_STARTLOC_CAPS", "ZMUI_STANDARD_CAPS", "ZMUI_NUKED_STARTLOC_CAPS", "ZMUI_STANDARD_DESC_NUKED", "menu_zm_map_signpost_nuketown", "menu_zm_nuked_zsurvival_nuked", 37, -110 ),
		new( "zm_highrise", "ZMUI_CLASSIC_ZM_HIGHRISE_CAPS", "ZMUI_ZCLASSIC_SHORT_CAPS", "ZMUI_CLASSIC_ZM_HIGHRISE_CAPS", "ZMUI_CLASSIC_DESC_ROOFTOP", "menu_zm_map_signpost_highrise", "menu_zm_highrise_zclassic_rooftop", 31, 121 ),
		new( "zm_prison", "ZMUI_CLASSIC_ZM_PRISON_CAPS", "ZMUI_ZCLASSIC_SHORT_CAPS", "ZMUI_CLASSIC_ZM_PRISON_CAPS", "ZMUI_CLASSIC_DESC_PRISON", "menu_zm_map_signpost_prison", "menu_zm_prison_zclassic_prison", 33, -132 ),
		new( "zm_buried", "ZMUI_CLASSIC_ZM_BURIED_CAPS", "ZMUI_ZCLASSIC_SHORT_CAPS", "ZMUI_CLASSIC_ZM_BURIED_CAPS", "ZMUI_CLASSIC_DESC_PROCESSING", "menu_zm_map_signpost_buried", "menu_zm_buried_zclassic_processing", -11, 17 ),
		new( "zm_tomb", "ZMUI_CLASSIC_ZM_TOMB_CAPS", "ZMUI_ZCLASSIC_SHORT_CAPS", "ZMUI_CLASSIC_ZM_TOMB_CAPS", "ZMUI_CLASSIC_DESC_TOMB", "menu_zm_map_signpost_tomb", "menu_zm_tomb_zclassic_tomb", 49, 4 )
	];

	static LobbyPlace Green( string map, string mode, string name, string about, string view ) => new( map, GreenRun, mode, name, about, "menu_zm_map_signpost_transit", view, 52, -119 );

	public static LobbyPlace Find( string map ) => All.FirstOrDefault( x => x.Map == map ) ?? All[0];

	/// <summary>What the lobby is painted with.</summary>
	public static IEnumerable<string> Pictures => All.SelectMany( x => new[] { x.Sign, x.View } ).Concat( ["ui_globe_zm", "menu_zm_background_main", "menu_zm_title_screen", "menu_zm_map_frame", "menu_zm_map_fog", "menu_zm_gamertag", "menu_lobby_ready", "menu_lobby_not_ready"] ).Concat( MapKind.All.Select( x => x.LoadPicture ) ).Distinct();
}

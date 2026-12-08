using System;

namespace Doom;

partial class GameMount
{
	internal static string DefaultMapTitle( string campaign, string mapName ) => campaign switch
	{
		"doom" => EpisodeTitle( DoomTitles, mapName, 1 ),
		"sigil" => EpisodeTitle( Sigil.MapTitles.First, mapName, 5 ),
		"sigil2" => EpisodeTitle( Sigil.MapTitles.Second, mapName, 6 ),
		"doom2" => NumberedTitle( Doom2Titles, mapName ),
		"tnt" => NumberedTitle( FinalDoom.MapTitles.Tnt, mapName ),
		"plutonia" => NumberedTitle( FinalDoom.MapTitles.Plutonia, mapName ),
		"nerve" => NumberedTitle( NoRestForTheLiving.MapTitles.Titles, mapName ),
		_ => null
	};

	private static string EpisodeTitle( string[] titles, string name, int firstEpisode )
	{
		if ( name is not ['E' or 'e', >= '1' and <= '6', 'M' or 'm', >= '1' and <= '9'] ) return null;
		int index = (name[1] - '0' - firstEpisode) * 9 + name[3] - '1';
		return (uint)index < titles.Length ? titles[index] : null;
	}

	private static string NumberedTitle( string[] titles, string name ) =>
		name.StartsWith( "MAP", StringComparison.OrdinalIgnoreCase ) && int.TryParse( name.AsSpan( 3 ), out int number )
		&& number >= 1 && number <= titles.Length ? titles[number - 1] : null;

	private static readonly string[] DoomTitles =
	[
		"Hangar", "Nuclear Plant", "Toxin Refinery",
		"Command Control", "Phobos Lab", "Central Processing",
		"Computer Station", "Phobos Anomaly", "Military Base",
		"Deimos Anomaly", "Containment Area", "Refinery",
		"Deimos Lab", "Command Center", "Halls of the Damned",
		"Spawning Vats", "Tower of Babel", "Fortress of Mystery",
		"Hell Keep", "Slough of Despair", "Pandemonium",
		"House of Pain", "Unholy Cathedral", "Mt. Erebus",
		"Limbo", "Dis", "Warrens",
		"Hell Beneath", "Perfect Hatred", "Sever the Wicked",
		"Unruly Evil", "They Will Repent", "Against Thee Wickedly",
		"And Hell Followed", "Unto the Cruel", "Fear",
	];

	private static readonly string[] Doom2Titles =
	[
		"Entryway", "Underhalls", "The Gantlet",
		"The Focus", "The Waste Tunnels", "The Crusher",
		"Dead Simple", "Tricks and Traps", "The Pit",
		"Refueling Base", "'O' of Destruction!", "The Factory",
		"Downtown", "The Inmost Dens", "Industrial Zone",
		"Suburbs", "Tenements", "The Courtyard",
		"The Citadel", "Gotcha!", "Nirvana",
		"The Catacombs", "Barrels o' Fun", "The Chasm",
		"Bloodfalls", "The Abandoned Mines", "Monster Condo",
		"The Spirit World", "The Living End", "Icon of Sin",
		"Wolfenstein", "Grosse",
	];
}

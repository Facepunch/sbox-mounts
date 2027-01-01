namespace IWEngine.ModernWarfare2;

// The ways to play, by the names and numbers of the game's own scripts
public sealed partial class Match
{
	/// <summary>Those that can be picked.</summary>
	static MatchMode[] Modes => Enum.GetValues<MatchMode>();
	static MatchMode PlayedMode => Modes.Contains( Mode ) ? Mode : MatchMode.TeamDeathmatch;
	static MatchMode NextMode => Modes[(Array.IndexOf( Modes, PlayedMode ) + 1) % Modes.Length];

	static string TitleOfMode( MatchMode mode ) => mode switch
	{
		MatchMode.FreeForAll => Words( "MPUI_DEATHMATCH", "Free-for-all" ),
		MatchMode.Domination => Words( "MPUI_DOMINATION", "Domination" ),
		MatchMode.SearchAndDestroy => Words( "MPUI_SEARCH_AND_DESTROY", "Search and Destroy" ),
		MatchMode.Demolition => Words( "MPUI_DEMOLITION", "Demolition" ),
		MatchMode.Sabotage => Words( "MPUI_SABOTAGE", "Sabotage" ),
		MatchMode.CaptureTheFlag => Words( "MPUI_CAPTURE_THE_FLAG", "Capture the Flag" ),
		MatchMode.Headquarters => Words( "MPUI_HEADQUARTERS", "Headquarters" ),
		_ => Words( "MPUI_WAR", "Team Deathmatch" )
	};

	/// <summary>What the announcer calls it.</summary>
	static string SpokenMode( MatchMode mode ) => mode switch { MatchMode.FreeForAll => "freeforall", MatchMode.Domination => "domination", MatchMode.SearchAndDestroy => "searchdestroy", MatchMode.Demolition => "demolition", MatchMode.Sabotage => "sabotage", MatchMode.CaptureTheFlag => "captureflag", MatchMode.Headquarters => "headquarters", _ => "team_deathmtch" };

	static string AboutMode( MatchMode mode ) => mode switch
	{
		MatchMode.FreeForAll => "Everyone is on their own. Every kill is worth 50 points.",
		MatchMode.Domination => "Capture the three flags and hold on to them. Every flag brings points for as long as it's yours.",
		MatchMode.SearchAndDestroy => "One side blows up one of two targets, the other stops them. Whoever dies is out until the next round.",
		MatchMode.Demolition => "One side has to destroy both targets before the time is up. Everyone comes back, and everyone has a bomb.",
		MatchMode.Sabotage => "There's one bomb for both sides. Take it to the enemy's base and blow that up.",
		MatchMode.CaptureTheFlag => "Steal the enemy's flag and bring it to your own. Every capture wins a round.",
		MatchMode.Headquarters => "Capture the headquarters and hold it for points. The side that has it gets no reinforcements until it's lost.",
		_ => "Two sides fight each other. Every enemy killed is worth 100 points for the team."
	};

	static int UsualLimit( MatchMode mode ) => mode switch { MatchMode.FreeForAll => 1000, MatchMode.Domination or MatchMode.Headquarters => 300, MatchMode.SearchAndDestroy or MatchMode.CaptureTheFlag => 4, MatchMode.Demolition => 2, MatchMode.Sabotage => 1, _ => 7500 };
	static int[] LimitsOf( MatchMode mode ) => mode switch { MatchMode.FreeForAll => [0, 250, 500, 750, 1000, 1500, 2000], MatchMode.Domination or MatchMode.Headquarters => [0, 100, 200, 300, 400, 500], MatchMode.SearchAndDestroy or MatchMode.CaptureTheFlag or MatchMode.Demolition => [0, 1, 2, 3, 4, 6], MatchMode.Sabotage => [0, 1, 2, 3], _ => [0, 1000, 2500, 5000, 7500, 10000] };
}

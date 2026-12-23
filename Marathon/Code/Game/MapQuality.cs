namespace Marathon.Game;

/// <summary>
/// How much of a map is there at once. Meshes, collision and what the engine needs for pathfinding take the memory; a map's
/// textures only take half a gigabyte, so these are the same for everyone.
/// </summary>
/// <param name="Detail">Share of the game's distance within which pieces have the levels of detail that are only seen from nearby.</param>
/// <param name="Sight">Share of the distance at which pieces that aren't large are there, on top of <see cref="MapKind.Sight"/>.</param>
/// <param name="Sizes">Pieces are gone beyond this many times their radius.</param>
/// <param name="Coarse">Levels of detail that end nearer than this, in metres, are left out: the next stands in for them.</param>
/// <param name="Far">Those that end nearer than this are only there while the camera is near.</param>
/// <param name="Ground">How near, in metres, a tile of ground has its finest level.</param>
/// <param name="Levels">Most levels of detail a piece has.</param>
/// <param name="Solid">Share of <see cref="MapKind.Solid"/>.</param>
/// <param name="Walked">How far around enemies, in metres, there is a navigation mesh.</param>
/// <param name="Kept">How much farther, in metres, pieces are kept than they are seen.</param>
/// <param name="Margin">How much farther, in metres, pieces are drawn than they are meant to be seen; more than the camera goes between two switches (<see cref="MarathonMap.Step"/>).</param>
/// <param name="Wide">How much farther everything is seen on a wide screen, at most. The engine picks levels of detail by size on screen.</param>
/// <param name="Lamps">Most lamps lit at once.</param>
/// <param name="Shadows">Share of the distance within which pieces cast shadows.</param>
/// <param name="Workers">How many threads make the map while it loads. Each has memory of its own to work in.</param>
internal sealed record MapQuality( string Name, float Detail, float Sight, float Sizes, float Coarse, float Far, float Ground, int Levels, float Solid, float Walked, float Kept, float Margin, float Wide, int Lamps, float Shadows, int Workers )
{
	static readonly MapQuality
		Performance = new( "performance", 0.8f, 0.45f, 70, 12, 60, 50, 3, 0.4f, 40, 10, 27, 1, 32, 0.5f, 6 ),
		Low = new( "low", 0.8f, 0.45f, 200, 4, 60, 90, 4, 0.55f, 50, 20, 32, 1.25f, 50, 0.75f, 8 ),
		Medium = new( "medium", 1, 0.7f, 400, 0, 60, 160, 8, 0.75f, 60, 35, 40, 2.5f, 80, 1, 12 ),
		High = new( "high", 1, 1, 10000, 0, 40, 400, 8, 1, 60, 50, 40, 2.5f, 120, 1, 16 );

	public static MapQuality Current => MapSettings.Quality switch
	{
		1 => Performance,
		2 => Low,
		3 => Medium,
		4 => High,
		_ => Fitting( Sandbox.Engine.SystemInfo.TotalMemory / 1e9f, Sandbox.Engine.SystemInfo.GpuMemory / 1e9f ),
	};

	/// <summary>
	/// What suits a computer with this much memory, in GB. 0 is unknown. How much of it is free can't be asked, so this leaves
	/// room for the game itself, addons and what else is running.
	/// </summary>
	static MapQuality Fitting( float memory, float video )
	{
		if ( memory < 24 || video < 7.5f ) return Performance;
		if ( memory < 40 || video < 9.5f ) return Low;
		return memory < 60 || video < 14 ? Medium : High;
	}
}

public static partial class MapSettings
{
	[ConVar( "marathon_map_quality", ConVarFlags.Saved, Help = "How much of a Marathon map is there at once: 0 by the computer's memory, 1 performance, 2 low, 3 medium, 4 high. Counts from the next map on." )]
	public static int Quality { get; set; }
}

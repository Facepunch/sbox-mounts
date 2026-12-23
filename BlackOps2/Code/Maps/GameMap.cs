using Sandbox.Mounting;

namespace BlackOps2;

/// <summary>One of the game's own maps, or a part of one.</summary>
/// <param name="Id">What it's called here.</param>
/// <param name="Mode">The game's name for how it's played and where. Things in a map can be there for only some of these.</param>
sealed record MapKind( string Id, string Title, string Zone, string Mode )
{
	/// <summary>Some fog is only for the roads of TranZit or the streets below Die Rise. Elsewhere it's much clearer.</summary>
	const float StopFog = 1400;
	const string Everywhere = "initial_spawn_points";
	static readonly char[] Gaps = [' ', ','];
	/// <summary>The ways to play that the game has names for.</summary>
	static readonly string[] Ways = ["zclassic", "zstandard", "zgrief", "zrace", "zmeat", "znml", "zcleansed", "zturned", "ztunnel"];

	/// <summary>The part of the map that is played on, if it's not all of it.</summary>
	public BBox? Area { get; init; }
	/// <summary>A model that keeps players in that part, and where it goes.</summary>
	public (string Model, Vector3 At)? Border { get; init; }
	/// <summary>The game's name for the places where players start.</summary>
	public string Starts { get; init; } = Everywhere;
	/// <summary>The mystery box is at one of these first. Otherwise the names of such places say so.</summary>
	public string[] FirstBoxes { get; init; } = [];
	/// <summary>Doors that never open, by their flags or kinds, and things that the game gets out of the way by itself.</summary>
	public string[] Shut { get; init; } = [];
	public string[] Gone { get; init; } = [];
	/// <summary>The power is on from the start, so doors that need it are open.</summary>
	public bool IsPowered { get; init; }
	/// <summary>A machine that would be somewhere nobody can go, by its place in another way of playing the same map.</summary>
	public (string Id, Transform At)? Moved { get; init; }
	/// <summary>What's higher here than in the game, by its name.</summary>
	public (string Name, float Up)[] Raised { get; init; } = [];
	/// <summary>Half of what's this far away can be seen, if the map's own fog is only for some of it.</summary>
	public float? Fog { get; init; }

	/// <summary>What belongs to the bus, which isn't there.</summary>
	static string[] BusParts => ["bus_path_blocker", "bus_door_blocker", "trigger_plow", "hatch_mantle", "hatch_clip", "ladder_mantle", "plow_clip", "cow_catcher_path_blocker", "diner_hatch_collision", "diner_hatch_mantle", "bus_buyable_weapon1"];

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MapKind[] All =>
	[
		new( "zm_nuked", "Nuketown Zombies", "zm_nuked", "zstandard_nuked" ),
		new( "zm_transit", "TranZit", "zm_transit", "zclassic_transit" ) { Fog = StopFog, Gone = BusParts },
		new( "zm_town", "Town", "zm_transit", "zstandard_town" )
		{
			Fog = StopFog, Gone = BusParts, IsPowered = true, Starts = "town_standard_player_spawns", FirstBoxes = ["town_chest", "town_chest_2"],
			Area = new( new Vector3( -500, -3300, -700 ), new Vector3( 3400, 2000, 1500 ) ), Border = ("zm_collision_transit_town_survival", new Vector3( 1363, 471, 0 ))
		},
		new( "zm_farm", "Farm", "zm_transit", "zstandard_farm" )
		{
			Fog = StopFog, Gone = BusParts, IsPowered = true, Starts = "farm_standard_player_spawns", Shut = ["OnFarm_enter"],
			Area = new( new Vector3( 6900, -7400, -700 ), new Vector3( 9400, -4000, 1500 ) )
		},
		new( "zm_station", "Bus Depot", "zm_transit", "zstandard_transit" )
		{
			Fog = StopFog, Gone = BusParts, Shut = ["local_electric_door"],
			Area = new( new Vector3( -8300, 4000, -700 ), new Vector3( -5600, 6300, 1500 ) ), Border = ("zm_collision_transit_busdepot_survival", new Vector3( -6896, 4744, 0 ))
		},
		new( "zm_highrise", "Die Rise", "zm_highrise", "zclassic_rooftop" )
		{
			// One lift waits behind closed doors a floor lower, and nobody can climb out of the shafts
			Raised = [("elevator_bldg3d_body", 177), ("elevator_delete", 40)], Fog = StopFog, Gone = ["elevator_bldg1a_body_door_clip", "leaper_traversal_clip", "zombie_traversal_clip", "elevator_mantle"]
		},
		new( "zm_prison", "Mob of the Dead", "zm_prison", "zclassic_prison" )
		{
			Gone = ["grief_clips", "docks_gate_1_monsterclip", "docks_gate_2_monsterclip"],
			// The bridge is only for those who fly there, and Pack-a-Punch with it
			Moved = ("pack_a_punch", new Transform( new Vector3( 888, 9057, 1544.5f ), Rotation.FromYaw( 180 ) )),
			Area = new( new Vector3( -20000, -20000, -3000 ), new Vector3( 20000, 20000, 5000 ) )
		},
		new( "zm_buried", "Buried", "zm_buried", "zclassic_processing" )
		{
			Gone = ["ghost_zone_door_clip", "start_platform", "start_platform_delayed_clip", "maze_fountain_clip", "sloth_fountain_clip"]
		},
		new( "zm_tomb", "Origins", "zm_tomb", "zclassic_tomb" )
		{
			FirstBoxes = ["bunker_tank_chest", "bunker_cp_chest"],
			Gone = ["tank_path_blocker", "chamber_entrance", "traversal_blocker", "junk_nml_chamber_clip", "clip_foot_bottom_tank", "clip_foot_bottom_wind"]
		}
	];

	public static MapKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	public string Path => $"maps/{Id}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	public bool IsIn( GameMount game ) => game.HasZone( Zone );

	public bool Has( Vector3 at ) => Area is not { } area || area.Contains( at );

	/// <summary>Whether something is there in this way of playing, by a list of names. A list without any is for all of them.</summary>
	public bool Fits( string names, bool named = false )
	{
		var ways = (names ?? "").Split( Gaps, StringSplitOptions.RemoveEmptyEntries ).Where( x => Ways.Any( x.StartsWith ) ).ToArray();
		if ( ways.Length == 0 ) return !named;
		string way = Mode.Split( '_' )[0];
		return ways.Contains( Mode ) || ways.Contains( way ) || ways.Contains( Mode.Replace( "_", "_perks_" ) );
	}

	/// <summary>The name of the place, without how it's played.</summary>
	string Place => Id == "zm_station" ? "station" : Mode.Split( '_' )[1];

	/// <summary>Things that block the roads of the smaller maps.</summary>
	public bool IsRoadblock( Dictionary<string, string> thing ) =>
		thing.GetValueOrDefault( "targetname" ) == "game_mode_object" && thing.GetValueOrDefault( "script_noteworthy" ) == Place && Fits( thing.GetValueOrDefault( "script_string" ), true );
}

/// <summary>
/// The scene of a map. It has only the light and a component that brings in the rest, as reading the map here would hold
/// up the game.
/// </summary>
sealed class GameMap( MapKind kind ) : SceneLoader<GameMount>
{
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => $"Black Ops II {kind.Title}";

	protected override void BuildScene()
	{
		var world = new GameObject( true, "World" );
		world.Tags.Add( "world" );
		world.AddComponent<MapFiller>().Map = kind.Id;

		var sun = new GameObject( world, true, "Sun" ) { WorldRotation = Rotation.From( 38, 215, 0 ) }.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 2.2f, 1.6f, 1.1f );
		sun.Shadows = true;
		new GameObject( world, true, "Ambient" ).AddComponent<AmbientLight>().Color = new Color( 0.36f, 0.32f, 0.32f );
		if ( Material.Load( Sky ) is { IsValid: true, IsError: false } sky )
		{
			var box = new GameObject( world, true, "Sky" ).AddComponent<SkyBox2D>();
			box.SkyMaterial = sky;
			box.Tint = new Color( 0.75f, 0.5f, 0.36f );
		}
	}
}

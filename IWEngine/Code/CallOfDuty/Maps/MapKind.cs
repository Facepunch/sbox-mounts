namespace IWEngine.CallOfDuty;

/// <summary>One of the game's multiplayer maps.</summary>
/// <param name="Id">The game's name for it, such as "mp_carentan".</param>
/// <param name="IsNewer">It came with United Offensive.</param>
sealed record MapKind( string Id, string Title, bool IsNewer = false )
{
	const string Start = "maps/mp/mp_";

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MapKind[] All =>
	[
		new( "mp_bocage", "Bocage" ), new( "mp_brecourt", "Brecourt" ), new( "mp_carentan", "Carentan" ), new( "mp_chateau", "Chateau" ), new( "mp_dawnville", "Dawnville" ), new( "mp_depot", "Depot" ),
		new( "mp_harbor", "Harbor" ), new( "mp_hurtgen", "Hurtgen" ), new( "mp_neuville", "Neuville" ), new( "mp_pavlov", "Pavlov" ), new( "mp_powcamp", "POW Camp" ), new( "mp_railyard", "Railyard" ),
		new( "mp_rocket", "Rocket" ), new( "mp_ship", "Ship" ), new( "mp_stalingrad", "Stalingrad" ), new( "mp_tigertown", "Tigertown" ),
		new( "mp_arnhem", "Arnhem", true ), new( "mp_berlin", "Berlin", true ), new( "mp_cassino", "Cassino", true ), new( "mp_foy", "Foy", true ), new( "mp_italy", "Italy", true ), new( "mp_kharkov", "Kharkov", true ),
		new( "mp_kursk", "Kursk", true ), new( "mp_ponyri", "Ponyri", true ), new( "mp_rhinevalley", "Rhine Valley", true ), new( "mp_sicily", "Sicily", true ), new( "mp_uo_stanjel", "Stanjel", true )
	];

	public static MapKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	public string File => $"maps/mp/{Id}.bsp";
	public string Path => $"maps/{Id}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	/// <summary>The picture that is shown while it loads.</summary>
	public string Picture => $"levelshots/{Id}";
}

/// <summary>What the scripts of a map say about it: who fights there, how the air is and what burns.</summary>
sealed class MapFacts
{
	public string Allies { get; private init; } = "american";
	public string Axis => "german";
	public Formats.MapScript Script { get; private init; }

	public static MapFacts Read( GameMount host, MapKind kind )
	{
		var script = Formats.MapScript.Read( host.ReadText( $"maps/mp/{kind.Id}.gsc" ), host.ReadText( $"maps/mp/{kind.Id}_fx.gsc" ) );
		return new() { Script = script, Allies = script.Settings.GetValueOrDefault( "allies" ) ?? "american" };
	}

	public string NationOf( Team team ) => team == Team.Axis ? Axis : Allies;

	/// <summary>The soldiers that fight for a side here.</summary>
	public SoldierKind[] SoldiersOf( GameMount host, Team team )
	{
		var nation = NationOf( team );
		var type = Script.Settings.GetValueOrDefault( $"{nation}_soldiertype" );
		bool winter = Script.Settings.GetValueOrDefault( $"{nation}_soldiervariation" ) == "winter";
		var own = host.Soldiers.Where( x => x.Nation == nation ).ToArray();
		var picked = own.Where( x => x.Type == type && x.IsWinter == winter ).ToArray();
		if ( picked.Length > 0 ) return picked;
		// Some leave it open who exactly comes
		return own.Where( x => x.Type == type ).ToArray() is { Length: > 0 } same ? same : own.Where( x => x.IsWinter == winter ).ToArray() is { Length: > 0 } dressed ? dressed : own;
	}
}

/// <summary>
/// The scene of a map. It has only the light and a component that brings in the rest, as reading the map here would hold
/// up the game.
/// </summary>
sealed class GameMap( MapKind kind ) : SceneLoader<GameMount>
{
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => $"Call of Duty {kind.Title}";

	protected override void BuildScene()
	{
		var world = new GameObject( true, "World" );
		world.Tags.Add( "world" );
		world.AddComponent<MapFiller>().Map = kind.Id;
		new GameObject( world, true, "Fog" ).AddComponent<GradientFog>( false );
		var sun = new GameObject( world, true, "Sun" ) { WorldRotation = Rotation.From( 45, 210, 0 ) }.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 0.6f, 0.6f, 0.55f );
		sun.Shadows = true;
		new GameObject( world, true, "Ambient" ).AddComponent<AmbientLight>().Color = new Color( 0.2f, 0.2f, 0.2f );
		if ( Material.Load( Sky ) is { IsValid: true, IsError: false } sky ) new GameObject( world, true, "Sky" ).AddComponent<SkyBox2D>().SkyMaterial = sky;
	}
}

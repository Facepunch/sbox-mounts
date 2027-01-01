namespace IWEngine.CallOfDuty4;

/// <summary>One of the game's own multiplayer maps.</summary>
/// <param name="Id">What it's called here.</param>
/// <param name="Zone">The game's own name for it.</param>
sealed record MapKind( string Id, string Title, string Zone )
{
	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MapKind[] All =>
	[
		new( "ambush", "Ambush", "mp_convoy" ),
		new( "backlot", "Backlot", "mp_backlot" ),
		new( "bloc", "Bloc", "mp_bloc" ),
		new( "bog", "Bog", "mp_bog" ),
		new( "broadcast", "Broadcast", "mp_broadcast" ),
		new( "chinatown", "Chinatown", "mp_carentan" ),
		new( "countdown", "Countdown", "mp_countdown" ),
		new( "crash", "Crash", "mp_crash" ),
		new( "creek", "Creek", "mp_creek" ),
		new( "crossfire", "Crossfire", "mp_crossfire" ),
		new( "district", "District", "mp_citystreets" ),
		new( "downpour", "Downpour", "mp_farm" ),
		new( "killhouse", "Killhouse", "mp_killhouse" ),
		new( "overgrown", "Overgrown", "mp_overgrown" ),
		new( "pipeline", "Pipeline", "mp_pipeline" ),
		new( "shipment", "Shipment", "mp_shipment" ),
		new( "showdown", "Showdown", "mp_showdown" ),
		new( "strike", "Strike", "mp_strike" ),
		new( "vacant", "Vacant", "mp_vacant" ),
		new( "wet_work", "Wet Work", "mp_cargoship" ),
		new( "winter_crash", "Winter Crash", "mp_crash_snow" )
	];

	public static MapKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	public string Path => $"maps/{Id}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	/// <summary>The picture that the game shows while it loads.</summary>
	public string Picture => $"loadscreen_{Zone}";
}

/// <summary>
/// The scene of a map. It has only the light and a component that brings in the rest, as reading the map here would hold
/// up the game.
/// </summary>
sealed class GameMap( MapKind kind ) : SceneLoader<GameMount>
{
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => $"Call of Duty 4 {kind.Title}";

	protected override void BuildScene()
	{
		var world = new GameObject( true, "World" );
		world.Tags.Add( "world" );
		world.AddComponent<MapFiller>().Map = kind.Id;

		var sun = new GameObject( world, true, "Sun" ) { WorldRotation = Rotation.From( 38, 215, 0 ) }.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 0.5f, 0.6f, 0.8f );
		sun.Shadows = true;
		new GameObject( world, true, "Ambient" ).AddComponent<AmbientLight>().Color = new Color( 0.2f, 0.22f, 0.26f );
		if ( Material.Load( Sky ) is { IsValid: true, IsError: false } sky ) new GameObject( world, true, "Sky" ).AddComponent<SkyBox2D>().SkyMaterial = sky;
	}
}

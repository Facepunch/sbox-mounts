namespace IWEngine.WorldAtWar;

/// <summary>One of the game's own maps.</summary>
/// <param name="Id">What it's called here.</param>
/// <param name="Picture">What is shown while it loads, by the name of the game's picture.</param>
/// <param name="About">The game's name for the text about it.</param>
sealed record MapKind( string Id, string Title, string Zone, string LoadPicture, string About )
{
	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MapKind[] All =>
	[
		new( "nacht_der_untoten", "Nacht der Untoten", "nazi_zombie_prototype", "loadscreen_zombie1", "MENU_ZOMBIE_MODE_DESC" ),
		new( "verruckt", "Verrückt", "nazi_zombie_asylum", "loadscreen_zombie_asylum", "PATCH_LEVEL_DESC_ZOM_ASYLUM" ),
		new( "shi_no_numa", "Shi No Numa", "nazi_zombie_sumpf", "loadscreen_zombie_sumpf", "PATCH_LEVEL_DESC_ZOM_SUMPF" ),
		new( "der_riese", "Der Riese", "nazi_zombie_factory", "loadscreen_zombie_factory", "PATCH_LEVEL_DESC_ZOM_FACTORY" )
	];

	public static MapKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	/// <summary>The file with the colours that its makers gave the finished picture. The first map has a general one.</summary>
	public string Vision => $"vision/zombie{(Zone.Contains( "prototype" ) ? "" : Zone["nazi_zombie".Length..])}.vision";

	public string Path => $"maps/{Id}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	public bool HasHounds => Id is "shi_no_numa" or "der_riese";
	/// <summary>Zombies reach through windows, which they learned after the first map.</summary>
	public bool HasReaching => Id != "nacht_der_untoten";
}

/// <summary>
/// The scene of a map. It has only the light and a component that brings in the rest, as reading the map here would hold
/// up the game.
/// </summary>
sealed class GameMap( MapKind kind ) : SceneLoader<GameMount>
{
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => $"World at War {kind.Title}";

	protected override void BuildScene()
	{
		var world = new GameObject( true, "World" );
		world.Tags.Add( "world" );
		world.AddComponent<MapFiller>().Map = kind.Id;

		var fog = new GameObject( world, true, "Fog" );
		fog.AddComponent<GradientFog>( false );
		fog.AddComponent<MapFog>().Map = kind.Id;

		var sun = new GameObject( world, true, "Sun" ) { WorldRotation = Rotation.From( 38, 215, 0 ) }.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 0.5f, 0.6f, 0.8f );
		sun.Shadows = true;
		new GameObject( world, true, "Ambient" ).AddComponent<AmbientLight>().Color = new Color( 0.2f, 0.22f, 0.26f );
		if ( Material.Load( Sky ) is { IsValid: true, IsError: false } sky ) new GameObject( world, true, "Sky" ).AddComponent<SkyBox2D>().SkyMaterial = sky;
	}
}

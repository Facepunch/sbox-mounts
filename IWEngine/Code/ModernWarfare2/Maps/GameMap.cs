namespace IWEngine.ModernWarfare2;

/// <summary>One of the game's own multiplayer maps.</summary>
/// <param name="Id">What it's called here.</param>
/// <param name="Zone">The game's own name for it.</param>
sealed record MapKind( string Id, string Title, string Zone )
{
	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MapKind[] All =>
	[
		new( "afghan", "Afghan", "mp_afghan" ),
		new( "derail", "Derail", "mp_derail" ),
		new( "estate", "Estate", "mp_estate" ),
		new( "favela", "Favela", "mp_favela" ),
		new( "highrise", "Highrise", "mp_highrise" ),
		new( "invasion", "Invasion", "mp_invasion" ),
		new( "karachi", "Karachi", "mp_checkpoint" ),
		new( "quarry", "Quarry", "mp_quarry" ),
		new( "rundown", "Rundown", "mp_rundown" ),
		new( "rust", "Rust", "mp_rust" ),
		new( "scrapyard", "Scrapyard", "mp_boneyard" ),
		new( "skidrow", "Skidrow", "mp_nightshift" ),
		new( "sub_base", "Sub Base", "mp_subbase" ),
		new( "terminal", "Terminal", "mp_terminal" ),
		new( "underpass", "Underpass", "mp_underpass" ),
		new( "wasteland", "Wasteland", "mp_brecourt" )
	];

	public static MapKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	public string Path => $"maps/{Id}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	/// <summary>The picture that the game shows of it in its menus.</summary>
	public string Picture => $"preview_{Zone}";
}

/// <summary>
/// The scene of a map. It has only the light and a component that brings in the rest, as reading the map here would hold
/// up the game.
/// </summary>
sealed class GameMap( MapKind kind ) : SceneLoader<GameMount>
{
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => $"Modern Warfare 2 {kind.Title}";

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

using Sandbox.Mounting;

namespace BlackOps2;

/// <summary>One of the game's own maps.</summary>
sealed record MapKind( string Zone, string Title )
{
	public static MapKind[] All => [new( "zm_nuked", "Nuketown Zombies" )];

	public string Path => $"maps/{Zone}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	public bool IsIn( GameMount game ) => game.HasZone( Zone );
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
		world.AddComponent<MapFiller>().Zone = kind.Zone;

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

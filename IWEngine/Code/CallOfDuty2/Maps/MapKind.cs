namespace IWEngine.CallOfDuty2;

/// <summary>One of the game's multiplayer maps.</summary>
/// <param name="Id">The game's name for it, such as "mp_carentan".</param>
sealed record MapKind( string Id, string Title )
{
	const string Start = "maps/mp/mp_";

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MapKind[] All =>
	[
		new( "mp_farmhouse", "Beltot, France" ), new( "mp_brecourt", "Brecourt, France" ), new( "mp_burgundy", "Burgundy, France" ), new( "mp_trainstation", "Caen, France" ), new( "mp_carentan", "Carentan, France" ),
		new( "mp_decoy", "El Alamein, Egypt" ), new( "mp_leningrad", "Leningrad, Russia" ), new( "mp_matmata", "Matmata, Tunisia" ), new( "mp_downtown", "Moscow, Russia" ), new( "mp_harbor", "Rostov, Russia" ),
		new( "mp_dawnville", "St. Mere Eglise, France" ), new( "mp_railyard", "Stalingrad, Russia" ), new( "mp_toujane", "Toujane, Tunisia" ), new( "mp_breakout", "Villers-Bocage, France" ), new( "mp_rhine", "Wallendar, Germany" )
	];

	public static MapKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	public string File => $"maps/mp/{Id}.d3dbsp";
	public string Path => $"maps/{Id}";
	public string FullPath => $"mount://{GameMount.Id}/{Path}.scene";
	/// <summary>The picture that is shown while it loads.</summary>
	public string Picture => $"loadscreen_{Id}";
}

/// <summary>What the scripts of a map say about it: who fights there, how the air is and what burns.</summary>
sealed class MapFacts
{
	public string Allies { get; private init; } = "american";
	public string Axis => "german";
	public Formats.MapScript Script { get; private init; }
	/// <summary>Which way north is, in degrees.</summary>
	public float North { get; init; }

	public static MapFacts Read( GameMount host, MapKind kind, float north = 0 )
	{
		var script = Formats.MapScript.Read( host.ReadText( $"maps/mp/{kind.Id}.gsc" ), host.ReadText( $"maps/mp/{kind.Id}_fx.gsc" ) );
		return new() { North = north, Script = script, Allies = script.Settings.GetValueOrDefault( "allies" ) ?? "american" };
	}

	public string NationOf( Team team ) => team == Team.Axis ? Axis : Allies;

	/// <summary>The soldiers that fight for a side here.</summary>
	public SoldierKind[] SoldiersOf( GameMount host, Team team )
	{
		var nation = NationOf( team );
		var type = Script.Settings.GetValueOrDefault( $"{nation}_soldiertype" );
		var own = host.Soldiers.Where( x => x.Nation == nation ).ToArray();
		if ( type == "coats" ) type = "coat";
		return own.Where( x => x.Type == type ).ToArray() is { Length: > 0 } picked ? picked : own;
	}
}

/// <summary>
/// The scene of a map. It has only the light and a component that brings in the rest, as reading the map here would hold
/// up the game.
/// </summary>
sealed class GameMap( MapKind kind ) : SceneLoader<GameMount>
{
	const string Sky = "materials/skybox/skybox_day_01.vmat";

	public override string Title => $"Call of Duty 2 {kind.Title}";

	protected override void BuildScene()
	{
		var world = new GameObject( true, "World" );
		world.Tags.Add( "world" );
		world.AddComponent<MapFiller>().Map = kind.Id;
		new GameObject( world, true, "Fog" ).AddComponent<Fog>( false );
		var sun = new GameObject( world, true, "Sun" ) { WorldRotation = Rotation.From( 45, 210, 0 ) }.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 0.6f, 0.6f, 0.55f );
		sun.Shadows = true;
		new GameObject( world, true, "Ambient" ).AddComponent<AmbientLight>().Color = new Color( 0.2f, 0.2f, 0.2f );
		if ( Material.Load( Sky ) is { IsValid: true, IsError: false } sky ) new GameObject( world, true, "Sky" ).AddComponent<SkyBox2D>().SkyMaterial = sky;
	}
}

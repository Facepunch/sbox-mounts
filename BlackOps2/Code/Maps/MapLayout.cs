using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A piece of a door or a pile of things in the way: something to see, or something solid that can't be seen.</summary>
/// <param name="Open">How it's turned when the way is free, for doors.</param>
/// <param name="Lift">Where it flies off to, for everything else.</param>
sealed record BarrierPart( string Model, ZoneBrush[] Blocks, Transform At, Rotation? Open, Vector3? Lift );

/// <summary>Something that is in the way until someone pays for it.</summary>
/// <param name="Counters">Where to stand to buy it.</param>
sealed record BarrierPlan( string Id, int Cost, bool IsDebris, BarrierPart[] Parts, Vector3[] Counters );

/// <summary>A place where a machine comes down, and its way there.</summary>
/// <param name="Speeds">How fast it goes from each point to the next, in inches per second.</param>
/// <param name="IsForRevive">Quick Revive only comes down at some of them.</param>
sealed record LandingPlan( Transform At, Vector3[] Path, float[] Speeds, bool IsForRevive );

/// <summary>Where the makers of a map put everything that belongs to the game itself.</summary>
sealed class MapLayout
{
	const string StartName = "initial_spawn_points", SpawnersEnd = "_zone_spawners", RiserName = "riser_location";
	const string BoxName = "treasure_chest_use", BoxShape = "_zbarrier", FirstBox = "start_chest";
	const string LandingName = "zm_random_machine", ReviveName = "solo_revive", PathStart = "perk_arrival_path_";
	/// <summary>Miles per hour in inches per second, and how fast things go that don't say.</summary>
	const float Mph = 17.6f, UsualSpeed = 105;

	public Transform[] Starts { get; private init; } = [];
	public BarrierPlan[] Barriers { get; private init; } = [];
	/// <summary>Guns and other things on the walls, by the game's names.</summary>
	public (string Ware, Transform At)[] Walls { get; private init; } = [];
	/// <summary>Where the mystery box can be, and whether it can be there at first.</summary>
	public (Transform At, bool First)[] Boxes { get; private init; } = [];
	public LandingPlan[] Landings { get; private init; } = [];
	/// <summary>Where zombies dig themselves out.</summary>
	public Vector3[] Risers { get; private init; } = [];
	/// <summary>Models that lie where a machine will be, until it comes.</summary>
	public (string Model, Transform At)[] Rubble { get; private init; } = [];
	/// <summary>Names of the things above, which aren't put up with the rest of the map.</summary>
	HashSet<string> _taken = [];

	public bool Has( Dictionary<string, string> entity ) => _taken.Contains( Get( entity, "targetname" ) );

	static string Get( Dictionary<string, string> entity, string key ) => entity?.GetValueOrDefault( key ) ?? "";
	static Vector3 Point( Dictionary<string, string> entity ) => Vector3.Parse( Get( entity, "origin" ) );
	static Rotation Turn( string angles ) => Vector3.Parse( angles ) is var turn ? new Angles( turn.x, turn.y, turn.z ).ToRotation() : default;

	public static Transform Place( Dictionary<string, string> entity ) => new( entity.ContainsKey( "origin" ) ? Point( entity ) : Vector3.Zero,
		entity.TryGetValue( "angles", out var angles ) ? Turn( angles ) : Rotation.Identity, entity.TryGetValue( "modelscale", out var scale ) ? scale.ToFloat( 1 ) : 1 );

	/// <summary>The solid blocks of something that can move, by its number.</summary>
	public static ZoneBrush[] BlocksOf( ZoneClip clip, Dictionary<string, string> entity ) =>
		Get( entity, "model" ) is ['*', .. var number] && int.TryParse( number, out int index ) && clip is not null && index < clip.Models.Length ? clip.Models[index] : null;

	public static MapLayout Read( ZoneAssets assets )
	{
		var entities = assets.Entities;
		var named = entities.Where( x => x.ContainsKey( "targetname" ) ).ToLookup( x => x["targetname"] );
		var linked = entities.Where( x => x.ContainsKey( "script_linkname" ) ).ToLookup( x => x["script_linkname"] );

		var barriers = entities.Where( x => Get( x, "targetname" ) is "zombie_door" or "zombie_debris" && x.ContainsKey( "target" ) ).GroupBy( x => x["target"] ).Select( triggers =>
		{
			bool debris = Get( triggers.First(), "targetname" ) == "zombie_debris";
			var parts = named[triggers.Key].Where( x => x.ContainsKey( "model" ) ).Select( x =>
			{
				var blocks = BlocksOf( assets.Clip, x );
				Vector3? lift = debris && blocks is null && linked[Get( x, "script_linkto" )].FirstOrDefault() is { } goal ? Point( goal ) : null;
				Rotation? open = !debris && x.TryGetValue( "script_angles", out var angles ) ? Turn( angles ) : null;
				return new BarrierPart( blocks is null ? x["model"] : null, blocks, Place( x ), open, lift );
			} ).ToArray();
			return new BarrierPlan( triggers.Key, Get( triggers.First(), "zombie_cost" ).ToInt( 1000 ), debris, parts, triggers.Select( Point ).ToArray() );
		} ).Where( x => x.Parts.Length > 0 ).ToArray();

		var starts = named[StartName].Select( Place ).ToArray();
		if ( starts.Length == 0 ) starts = entities.Where( x => Get( x, "classname" ) == "info_player_start" ).Select( Place ).ToArray();

		// The box itself says better how it's turned than the place to use it
		var boxes = named[BoxName].Select( x => (Place( entities.FirstOrDefault( y => Get( y, "script_noteworthy" ) == Get( x, "script_noteworthy" ) + BoxShape ) ?? x ), Get( x, "script_noteworthy" ).StartsWith( FirstBox )) ).ToArray();

		var landings = new List<LandingPlan>();
		var rubble = new List<(string, Transform)>();
		var taken = new HashSet<string>();
		foreach ( var machine in entities.Where( x => Get( x, "script_noteworthy" ) == LandingName ) )
		{
			if ( named[Get( machine, "target" )].FirstOrDefault() is not { } ground ) continue;
			var path = new List<Vector3>();
			var speeds = new List<float>();
			var node = named[PathStart + Get( machine, "script_int" )].FirstOrDefault();
			while ( node is not null && path.Count < 32 )
			{
				path.Add( Point( node ) );
				speeds.Add( Get( node, "speed" ).ToFloat( UsualSpeed ) * Mph );
				node = named[Get( node, "target" )].FirstOrDefault( x => Get( x, "classname" ) == "info_vehicle_node" );
			}
			landings.Add( new( Place( ground ), path.ToArray(), speeds.ToArray(), Get( machine, "targetname" ) == ReviveName ) );
			foreach ( var pile in named[Get( ground, "target" )].Where( x => Get( x, "classname" ) == "script_model" ) )
			{
				rubble.Add( (pile["model"], Place( pile )) );
				taken.Add( pile["targetname"] );
			}
		}
		if ( assets.Models.ContainsKey( FakeBox ) ) rubble.AddRange( boxes.Select( x => (FakeBox, x.Item1) ) );

		taken.UnionWith( barriers.Select( x => x.Id ) );
		return new()
		{
			Starts = starts,
			Barriers = barriers,
			Boxes = boxes,
			Landings = landings.ToArray(),
			Rubble = rubble.ToArray(),
			Walls = entities.Where( x => x.ContainsKey( "zombie_weapon_upgrade" ) ).Select( x => (x["zombie_weapon_upgrade"], Place( x )) ).ToArray(),
			Risers = entities.Where( x => Get( x, "targetname" ).EndsWith( SpawnersEnd ) && Get( x, "script_noteworthy" ) == RiserName ).Select( Point ).ToArray(),
			_taken = taken
		};
	}

	const string FakeBox = "p6_anim_zm_magic_box_fake";
}

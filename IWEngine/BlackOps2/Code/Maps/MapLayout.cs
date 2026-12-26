using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A piece of a door or a pile of things in the way: something to see, or something solid that can't be seen.</summary>
/// <param name="Open">Where it is and how it's turned when the way is free, for doors.</param>
/// <param name="Lift">Where it flies off to, for everything else.</param>
sealed record BarrierPart( string Model, ZoneBrush[] Blocks, Transform At, Transform? Open, Vector3? Lift );

/// <summary>Something that is in the way until someone pays for it.</summary>
/// <param name="Counters">Where to stand to buy it.</param>
/// <param name="StartsOpen">Nobody has to pay for it.</param>
sealed record BarrierPlan( string Id, int Cost, bool IsDebris, BarrierPart[] Parts, Vector3[] Counters, bool StartsOpen )
{
	/// <summary>It opens by itself once the power is on. Nobody would get to the switch if that was the only way.</summary>
	public bool OpensWithPower { get; init; }
	/// <summary>It's open for as long as there's a Turbine next to it.</summary>
	public bool NeedsTurbine { get; init; }
	/// <summary>Only the dead can open it.</summary>
	public bool NeedsShock { get; init; }
}

/// <summary>Something that turns on the power: a switch, or a generator that has to be guarded while it starts.</summary>
/// <param name="Parts">What moves when someone throws the switch, the lever itself first.</param>
sealed record PowerPlan( string Id, string Title, bool IsGenerator, Vector3 Counter, Vector3 Middle, (string Model, Transform At)[] Parts );

/// <summary>A place where a machine comes down, and its way there.</summary>
/// <param name="Speeds">How fast it goes from each point to the next, in inches per second.</param>
/// <param name="IsForRevive">Quick Revive only comes down at some of them.</param>
sealed record LandingPlan( Transform At, Vector3[] Path, float[] Speeds, bool IsForRevive );

/// <summary>Where the makers of a map put everything that belongs to the game itself.</summary>
sealed partial class MapLayout
{
	const string SpawnersPart = "_spawner", RiserName = "riser_location", WalkerName = "spawn_location";
	const string MachineName = "zm_perk_machine", GiantDebris = "sloth_barricade", VaultDoor = "town_bunker_door", Bookcase = "zombie_sliding_bookcase", PowerDoor = "electric_door", TurbineDoor = "local_electric_door";
	const string BoxName = "treasure_chest_use", BoxShape = "_zbarrier", FirstBox = "start_chest";
	const string LandingName = "zm_random_machine", ReviveName = "solo_revive", PathStart = "perk_arrival_path_";
	const string JumpStart = "node_negotiation_begin", JumpEnd = "node_negotiation_end", LiftPart = "elevator_";
	/// <summary>Miles per hour in inches per second, and how fast things go that don't say.</summary>
	const float Mph = 17.6f, UsualSpeed = 105;

	public Transform[] Starts { get; private init; } = [];
	public BarrierPlan[] Barriers { get; private init; } = [];
	/// <summary>Guns and other things on the walls, by the game's names.</summary>
	public (string Ware, Transform At)[] Walls { get; private init; } = [];
	/// <summary>Where the mystery box can be, and whether it can be there at first.</summary>
	public (Transform At, bool First)[] Boxes { get; private init; } = [];
	public LandingPlan[] Landings { get; private init; } = [];
	/// <summary>Perks and the like that are always at the same place, by our names.</summary>
	public (string Id, Transform At)[] Machines { get; private init; } = [];
	/// <summary>Machines that trade places from game to game, with as many places.</summary>
	public (string[] Ids, Transform[] Places)[] Mixed { get; private init; } = [];
	/// <summary>Where zombies come from, and in which part of the map that is.</summary>
	public (Vector3 At, string Zone)[] Risers { get; private init; } = [];
	/// <summary>The parts of the map. Zombies only come from where players are, and next to that.</summary>
	public (string Name, Volume Place)[] Zones { get; private init; } = [];
	/// <summary>Where zombies can jump, climb or drop, one way each.</summary>
	public (Vector3 From, Vector3 To, string Move)[] Jumps { get; private init; } = [];
	public FloorPlan[] Floors { get; private init; } = [];
	/// <summary>Whoever gets in there is gone, and where nobody can lie down.</summary>
	public Volume[] Pits { get; private init; } = [];
	public Volume[] NoProne { get; private init; } = [];
	/// <summary>What each part of the map sounds like. A higher rank counts more.</summary>
	public (string Room, int Rank, Volume Place)[] Rooms { get; private init; } = [];
	/// <summary>Models that lie where a machine will be, until it comes.</summary>
	public WindowPlan[] Windows { get; private init; } = [];
	public PowerPlan[] Switches { get; private init; } = [];
	public (string Model, Transform At)[] Rubble { get; private init; } = [];
	/// <summary>Names of the things above, which aren't put up with the rest of the map.</summary>
	HashSet<string> _taken = [];
	MapKind _kind;

	/// <summary>Whether something isn't just a part of the map: it's one of the things above, or not there at all in this way of playing.</summary>
	public bool Has( Dictionary<string, string> entity ) => _taken.Contains( Get( entity, "targetname" ) ) || IsMannequin( entity ) || !IsThere( _kind, entity );

	static bool IsThere( MapKind kind, Dictionary<string, string> entity )
	{
		if ( kind.Gone.Contains( Get( entity, "targetname" ) ) || kind.Gone.Contains( Get( entity, "script_noteworthy" ) ) || !kind.Fits( Get( entity, "script_gameobjectname" ) ) ) return false;
		return !Get( entity, "script_parameters" ).Split( ' ' ).Contains( $"{kind.Mode.Split( '_' )[0][1..]}_remove" );
	}

	static bool IsZone( Dictionary<string, string> entity ) => Get( entity, "script_noteworthy" ) == "player_volume";
	static string Get( Dictionary<string, string> entity, string key ) => entity?.GetValueOrDefault( key ) ?? "";
	static Vector3 Point( Dictionary<string, string> entity ) => Vector3.Parse( Get( entity, "origin" ) );
	static Rotation Turn( string angles ) => Vector3.Parse( angles ) is var turn ? new Angles( turn.x, turn.y, turn.z ).ToRotation() : default;

	public static Transform Place( Dictionary<string, string> entity ) => new( entity.ContainsKey( "origin" ) ? Point( entity ) : Vector3.Zero,
		entity.TryGetValue( "angles", out var angles ) ? Turn( angles ) : Rotation.Identity, entity.TryGetValue( "modelscale", out var scale ) ? scale.ToFloat( 1 ) : 1 );

	/// <summary>The solid blocks of something that can move, by its number.</summary>
	public static ZoneBrush[] BlocksOf( ZoneClip clip, Dictionary<string, string> entity ) =>
		Get( entity, "model" ) is ['*', .. var number] && int.TryParse( number, out int index ) && clip is not null && index < clip.Models.Length ? clip.Models[index] : null;

	/// <summary>The space that something without a shape takes up, such as a place where something happens.</summary>
	static Volume VolumeOf( ZoneClip clip, Dictionary<string, string> entity ) => BlocksOf( clip, entity ) is { Length: > 0 } blocks ? new Volume( blocks, Place( entity ) ) : null;

	const string HoleName = "hole_breakthrough", PlatformName = "start_platform", PlatformClip = "start_platform_delayed_clip";

	static FloorPlan[] FindFloors( ZoneClip clip, ILookup<string, Dictionary<string, string>> named )
	{
		(Transform, ZoneBrush[], float)[] PartsOf( string name, float later = 0 ) => named[name].Select( x => (Place( x ), BlocksOf( clip, x ), later) ).Where( x => x.Item2 is { Length: > 0 } ).ToArray();
		var floors = named[HoleName].Where( x => VolumeOf( clip, x ) is not null ).Select( x => new FloorPlan( Get( x, "script_string" ), VolumeOf( clip, x ), PartsOf( Get( x, "target" ) ), 0, Get( x, "script_int" ).ToInt(), null, "zmb_floor_collapse" ) ).ToList();
		// The one with a gun on it shakes for a while, and there's no jumping back up right away
		if ( named[$"{PlatformName}_trig"].FirstOrDefault() is { } step && VolumeOf( clip, step ) is { } over )
			floors.Add( new( "cw_fall", over, [.. PartsOf( PlatformName ), .. PartsOf( PlatformClip, 3 )], 2, 410, "zmb_catwalk_shake", "zmb_catwalk_fall" ) );
		// Someone has to blow this one up, and it's only a floor to the zombies' ways
		if ( named["maze_fountain_clip"].FirstOrDefault() is { } clipped && VolumeOf( clip, clipped ) is { } around )
			floors.Add( new( MazeFountain, around, [.. PartsOf( "maze_fountain_clip" ), .. PartsOf( "maze_fountain_collmap" )], 0, 0, null, "zmb_floor_collapse" ) { NeedsBlast = true } );
		return floors.ToArray();
	}

	/// <summary>The game's names for perks, and what they are here.</summary>
	static string MachineOf( Dictionary<string, string> entity ) => Get( entity, "script_noteworthy" ) switch
	{
		"specialty_armorvest" => "juggernog",
		"specialty_rof" => "double_tap",
		"specialty_fastreload" => "speed_cola",
		"specialty_quickrevive" => "quick_revive",
		"specialty_longersprint" => "stamin_up",
		"specialty_additionalprimaryweapon" => "mule_kick",
		"specialty_deadshot" => "deadshot",
		"specialty_flakjacket" => "phd_flopper",
		"specialty_scavenger" => "tombstone",
		"specialty_finalstand" => "whos_who",
		"specialty_nomotionsensor" => "vulture_aid",
		"specialty_grenadepulldeath" => "electric_cherry",
		"specialty_weapupgrade" => "pack_a_punch",
		_ => null
	};

	/// <summary>In the high-rises, machines are in the lifts. Which one is in which is different each time, but they stay in the same building.</summary>
	static (string[], Transform[])[] FindLifts( ILookup<string, Dictionary<string, string>> named ) =>
		new (string[] Ids, string[] Lifts)[] { (["quick_revive", "whos_who", "speed_cola"], ["1b", "1c", "1d"]), (["juggernog", "double_tap", "mule_kick", "pack_a_punch"], ["3", "3b", "3c", "3d"]) }
			.Select( x => (x.Ids, x.Lifts.SelectMany( y => named[$"elevator_bldg{y}_body"].Take( 1 ) ).Select( Place ).Select( y => y.WithRotation( y.Rotation * Rotation.FromYaw( 270 ) ) ).ToArray()) ).Where( x => x.Item2.Length == x.Ids.Length ).ToArray();

	const string WindowName = "exterior_goal", BoardModel = "zbarrierboardmodel";
	const string SwitchLever = "elec_switch", SwitchButton = "use_elec_switch", BuiltLever = "powerswitch_p6_zm_buildable_pswitch_lever", BuiltHand = "powerswitch_p6_zm_buildable_pswitch_hand", BuiltButton = "powerswitch_buildable_trigger_power", GeneratorName = "s_generator";
	static string[] LeverNames => [SwitchLever, BuiltLever, BuiltHand];

	static WindowPlan[] FindWindows( MapKind kind, ILookup<string, Dictionary<string, string>> named ) => named[WindowName].Where( x => IsThere( kind, x ) ).Select( goal =>
	{
		var parts = named[Get( goal, "target" )].Where( x => IsThere( kind, x ) ).ToArray();
		if ( parts.FirstOrDefault( x => Get( x, "classname" ).Contains( "WoodBarrier" ) ) is not { } boards ) return null;
		var models = Enumerable.Range( 1, ZombiesMode.BoardCount ).Select( x => Get( boards, BoardModel + x ) ).ToArray();
		if ( models.Any( string.IsNullOrEmpty ) ) return null;
		var frame = Place( boards );
		var counter = frame.PointToWorld( new Vector3( 47, 0, -BarredWindow.FrameHeight ) );
		return new WindowPlan( Get( goal, "target" ), frame, counter, models );
	} ).Where( x => x is not null ).ToArray();

	static PowerPlan[] FindSwitches( MapKind kind, Dictionary<string, string>[] entities, ILookup<string, Dictionary<string, string>> named )
	{
		var generators = named[GeneratorName].OrderBy( x => Get( x, "script_int" ).ToInt() ).Select( x => new PowerPlan( Get( x, "script_noteworthy" ), $"generator {Get( x, "script_int" )}", true, Point( x ), Point( x ), [] ) ).ToArray();
		if ( generators.Length > 0 ) return generators;
		// Some are in pieces all over the place until someone builds them. Here they are done already
		(string Model, Transform At)[] PartsOf( params string[] names ) => names.SelectMany( x => named[x].Where( y => Get( y, "classname" ) == "script_model" && y.ContainsKey( "model" ) && IsThere( kind, y ) ).Take( 1 ) ).Select( x => (x["model"], Place( x )) ).ToArray();
		foreach ( var (button, parts) in new[] { (SwitchButton, PartsOf( SwitchLever )), (BuiltButton, PartsOf( BuiltLever, BuiltHand )) } )
			if ( parts.Length > 0 && named[button].FirstOrDefault( x => IsThere( kind, x ) ) is { } place ) return [new( "power", "turn on the power", false, Point( place ), parts[0].At.Position, parts )];
		return [];
	}

	/// <summary>Everything on the part of the map that's played on, where it is here.</summary>
	public static Dictionary<string, string>[] EntitiesOf( MapKind kind, ZoneAssets assets ) =>
		assets.Entities.Where( x => !x.ContainsKey( "origin" ) || kind.Has( Point( x ) ) ).Select( x =>
		{
			float up = kind.Raised.FirstOrDefault( y => y.Name == Get( x, "targetname" ) ).Up;
			if ( up == 0 ) return x;
			var at = Point( x );
			return new Dictionary<string, string>( x ) { ["origin"] = FormattableString.Invariant( $"{at.x} {at.y} {at.z + up}" ) };
		} ).ToArray();

	public static MapLayout Read( MapKind kind, ZoneAssets assets )
	{
		var entities = EntitiesOf( kind, assets );
		var named = entities.Where( x => x.ContainsKey( "targetname" ) ).ToLookup( x => x["targetname"] );
		var zones = new Dictionary<string, string>();
		foreach ( var zone in entities.Where( IsZone ) ) zones.TryAdd( Get( zone, "target" ), Get( zone, "targetname" ) );
		var linked = entities.Where( x => x.ContainsKey( "script_linkname" ) ).ToLookup( x => x["script_linkname"] );

		bool hasTurbine = CanBuild( kind ) && named["turbine_buildable_trigger"].Any();
		var barriers = entities.Where( x => (Get( x, "targetname" ) is "zombie_door" or "zombie_debris" or GiantDebris or VaultDoor || Get( x, "script_noteworthy" ) == Bookcase) && x.ContainsKey( "target" ) && IsThere( kind, x ) && !kind.Shut.Contains( Get( x, "script_flag" ) ) && !kind.Shut.Contains( Get( x, "script_noteworthy" ) ) ).GroupBy( x => x["target"] ).Select( triggers =>
		{
			bool debris = Get( triggers.First(), "targetname" ) is "zombie_debris" or GiantDebris;
			bool free = Get( triggers.First(), "targetname" ) is GiantDebris or VaultDoor, slides = Get( triggers.First(), "script_noteworthy" ) == Bookcase;
			// Vault doors are what is used and what moves at once
			var parts = named[triggers.Key].Concat( triggers.Where( x => Get( x, "targetname" ) == VaultDoor ) ).Where( x => x.ContainsKey( "model" ) ).Select( x =>
			{
				var blocks = BlocksOf( assets.Clip, x );
				Vector3? lift = debris && blocks is null && linked[Get( x, "script_linkto" )].FirstOrDefault() is { } goal ? Point( goal ) : null;
				bool goes = Get( x, "script_noteworthy" ) == "clip" || Get( x, "script_string" ) == "clip";
				var at = Place( x );
				Transform? open = debris || goes ? null
					: x.TryGetValue( "script_vector", out var way ) && Get( x, "script_string" ) != "rotate" ? at.WithPosition( at.Position + Vector3.Parse( way ) )
					: x.TryGetValue( "script_angles", out var angles ) ? at.WithRotation( Turn( angles ) ) : null;
				return new BarrierPart( blocks is null ? x["model"] : null, blocks, at, open, lift );
			} ).Where( x => x.Blocks is not null || x.Model[0] != '*' ).ToArray();
			// Some doors need a Turbine. They cost nothing where nobody can build one. Nor is there a giant to smash what only he can.
			// Vaults take a grenade in the game, and bookcases slide away for anyone who comes close
			bool power = triggers.All( x => Get( x, "script_noteworthy" ).EndsWith( PowerDoor ) );
			return new BarrierPlan( triggers.Key, power || free || slides ? 0 : Get( triggers.First(), "zombie_cost" ).ToInt( 1000 ), debris, parts, triggers.Select( Point ).ToArray(), power && kind.IsPowered || slides ) { OpensWithPower = power && !kind.IsPowered && triggers.All( x => Get( x, "script_noteworthy" ) == PowerDoor ), NeedsShock = CanBuild( kind ) && triggers.All( x => Get( x, "script_noteworthy" ) == VeilName ), NeedsTurbine = hasTurbine && triggers.All( x => Get( x, "script_noteworthy" ) == TurbineDoor ) };
		} ).Where( x => x.Parts.Length > 0 ).ToArray();

		if ( FindGates( named ) is { } gates ) barriers = [.. barriers, gates];

		var starts = named[kind.Starts].Where( x => kind.Fits( Get( x, "script_string" ) ) ).Select( Place ).ToArray();
		if ( starts.Length == 0 ) starts = entities.Where( x => Get( x, "classname" ) == "info_player_start" ).Select( Place ).ToArray();

		// The box itself says better how it's turned than the place to use it
		var boxes = named[BoxName].Select( x => (Place( entities.FirstOrDefault( y => Get( y, "script_noteworthy" ) == Get( x, "script_noteworthy" ) + BoxShape ) ?? x ),
			kind.FirstBoxes.Length > 0 ? kind.FirstBoxes.Contains( Get( x, "script_noteworthy" ) ) : Get( x, "script_noteworthy" ).StartsWith( FirstBox )) ).ToArray();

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
		var floors = FindFloors( assets.Clip, named );
		taken.UnionWith( named[HoleName].Select( x => Get( x, "target" ) ) );
		if ( floors.Length > 0 ) taken.UnionWith( [PlatformName, PlatformClip] );
		Volume[] Areas( string name ) => named[name].Select( x => VolumeOf( assets.Clip, x ) ).Where( x => x is not null ).ToArray();
		taken.Add( VaultDoor );
		// Lifts also stand wherever they stop, only to tell where that is
		foreach ( var lift in entities.Where( x => Get( x, "targetname" ) is var name && name.StartsWith( LiftPart ) && name.EndsWith( "_body" ) ) )
			for ( var stop = Get( lift, "target" ); stop != "" && taken.Add( stop ); stop = Get( named[stop].FirstOrDefault(), "target" ) ) { }
		var rides = FindRides( kind, assets, named ).ToArray();
		if ( rides.Length > 0 ) taken.UnionWith( ["zipline_gondola", "gondola_gates", "gondola_doors", "gondola_landing_gates", "gondola_landing_doors", .. entities.Select( x => Get( x, "targetname" ) ).Where( x => x.StartsWith( LiftPart ) && x.EndsWith( "_body" ) )] );
		var mixed = FindLifts( named );
		var switches = kind.IsPowered ? [] : FindSwitches( kind, entities, named );
		taken.UnionWith( switches.Where( x => !x.IsGenerator ).SelectMany( _ => LeverNames ) );
		var machines = mixed.Length > 0 ? [] : named[MachineName].Where( x => kind.Fits( Get( x, "script_string" ) ) && MachineOf( x ) is not null ).Select( x => (Id: MachineOf( x ), At: Place( x )) ).ToArray();
		var builds = CanBuild( kind ) ? FindBuilds( kind, assets, named, machines ) : [];
		taken.UnionWith( BuildKind.All.Where( x => x.Trigger is not null ).SelectMany( x => named[x.Trigger] ).Concat( named[BuildKind.AnyBench] ).Select( x => Get( x, "target" ) ).Where( x => x != "" ) );
		taken.UnionWith( BuildKind.All.SelectMany( x => x.Parts ).Select( x => x.Name ) );
		taken.UnionWith( [VeilName, GateName + "_01", GateName + "_02", PanelName, ShockName] );
		var shocks = CanBuild( kind ) ? FindShocks( entities, named, barriers ) : [];
		// Those of the doors have names of their own
		taken.UnionWith( entities.Where( x => Get( x, "model" ) == ShockModel ).Select( x => Get( x, "targetname" ) ).Where( x => x != "" ) );
		if ( named[ChairName + "1"].Any() ) taken.UnionWith( Enumerable.Range( 1, 4 ).Select( x => ChairName + x ) );
		taken.UnionWith( Enumerable.Range( 1, 3 ).Select( x => TubeName + x ) );
		taken.UnionWith( ["maze_fountain_clip", "maze_fountain_collmap", WaterName] );
		var banks = BanksOf( kind, named );
		var mannequins = entities.Where( IsMannequin ).ToArray();
		taken.UnionWith( mannequins.Select( x => Get( x, "target" ) ).Where( x => x != "" ) );
		taken.UnionWith( HandNames.Select( x => x.Item2 ) );
		return new()
		{
			Songs = SongsOf( kind ),
			Mannequins = mannequins.Select( x => named[Get( x, "target" )].FirstOrDefault() is { } solid ? new MannequinPlan( x["model"], Place( x ), BlocksOf( assets.Clip, solid ), Place( solid ) ) : new( x["model"], Place( x ), null, default ) ).ToArray(),
			Hands = HandNames.SelectMany( x => named[x.Item2].Take( 1 ).Select( y => (x.Item1, y["model"], Place( y )) ) ).ToArray(),
			Tubes = FindTubes( named ),
			Deposits = banks.In,
			Withdrawals = banks.Out,
			Lockers = banks.Lockers,
			Fountain = FindFountain( assets.Clip, named ),
			Shocks = shocks,
			Veils = shocks.Length == 0 ? [] : named[VeilName].Where( x => IsThere( kind, x ) ).Select( x => new VeilPlan( BlocksOf( assets.Clip, x ) is null ? Get( x, "model" ) : null, BlocksOf( assets.Clip, x ), Place( x ) ) ).Where( x => x.Blocks is { Length: > 0 } || x.Model is { Length: > 0 } && x.Model[0] != '*' ).ToArray(),
			Sparks = shocks.Length == 0 ? [] : named[SparkName].Select( Place ).ToArray(),
			Chairs = FindChairs( named ),
			Wakes = Enumerable.Range( 1, 5 ).SelectMany( x => named[WakeName + x].Take( 1 ) ).Select( Place ).ToArray(),
			Builds = builds,
			Starts = starts,
			Barriers = barriers,
			Boxes = boxes,
			Windows = FindWindows( kind, named ),
			Switches = switches,
			Floors = floors,
			Rides = rides,
			Pits = Areas( "instant_death" ),
			NoProne = Areas( "force_from_prone" ),
			Rooms = named["ambient_package"].Where( x => x.ContainsKey( "script_ambientroom" ) ).Select( x => (Get( x, "script_ambientroom" ), Get( x, "script_ambientpriority" ).ToInt(), VolumeOf( assets.Clip, x )) ).Where( x => x.Item3 is not null ).ToArray(),
			Landings = landings.ToArray(),
			Rubble = rubble.ToArray(),
			Machines = machines,
			Mixed = mixed,
			Walls = entities.Where( x => x.ContainsKey( "zombie_weapon_upgrade" ) && kind.Fits( Get( x, "script_noteworthy" ) ) && IsThere( kind, x ) ).Select( x => (x["zombie_weapon_upgrade"], Place( x )) ).ToArray(),
			Risers = entities.Where( x => Get( x, "targetname" ).Contains( SpawnersPart ) && Get( x, "script_noteworthy" ).Split( ' ' ).Any( y => y is RiserName or WalkerName ) && IsThere( kind, x ) ).Select( x => (Point( x ), zones.GetValueOrDefault( Get( x, "targetname" ) )) ).ToArray(),
			Zones = entities.Where( IsZone ).Select( x => (Get( x, "targetname" ), VolumeOf( assets.Clip, x )) ).Where( x => x.Item2 is not null ).ToArray(),
			// Those of lifts move with them
			Jumps = entities.Where( x => Get( x, "classname" ) == JumpStart && IsThere( kind, x ) && !Get( x, "script_noteworthy" ).StartsWith( LiftPart ) )
				.SelectMany( x => named[Get( x, "target" )].Where( y => Get( y, "classname" ) == JumpEnd ).Take( 1 ).Select( y => (Point( x ), Point( y ), Get( x, "animscript" )) ) ).ToArray(),
			_taken = taken,
			_kind = kind
		};
	}

	const string FakeBox = "p6_anim_zm_magic_box_fake";
}

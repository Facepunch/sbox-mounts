using System.Globalization;

namespace IWEngine.WorldAtWar;

/// <summary>Something in a map that isn't always where it was at first.</summary>
/// <param name="Shape">Its number among the shapes of the level, or -1 when it's a model.</param>
sealed record PartPlan( Transform At, int Shape, string Model )
{
	/// <summary>Where it goes when it opens.</summary>
	public Transform? Open { get; init; }
	/// <summary>Where it flies up to before it's gone.</summary>
	public Vector3? Lift { get; init; }
	/// <summary>Only there to stop people, and never seen.</summary>
	public bool IsWall { get; init; }
}

/// <summary>Something that is in the way until someone pays for it, or until the power is on.</summary>
/// <param name="Counters">Where to stand to buy it.</param>
sealed record BarrierPlan( string Id, int Cost, bool IsDebris, bool OpensWithPower, float Time, PartPlan[] Parts, Vector3[] Counters );

/// <summary>A window with boards or stones in it.</summary>
/// <param name="Frame">On the floor outside, with its front to the inside.</param>
/// <param name="Wall">How far away from there the boards are.</param>
/// <param name="Numbers">What the game's animations call each board, or 0.</param>
/// <param name="Reaches">Zombies claw at those who stand too close.</param>
sealed record WindowPlan( string Id, Transform Frame, float Wall, Vector3 Counter, PartPlan[] Boards, int[] Numbers, PartPlan[] Walls, bool Reaches );

/// <summary>Something for sale on a wall.</summary>
/// <param name="Show">What appears once someone has bought it.</param>
sealed record WallPlan( string Id, string Ware, int Cost, Vector3 Counter, PartPlan Show );

/// <param name="Rubble">What lies there while the box is somewhere else.</param>
sealed record BoxPlan( PartPlan Base, PartPlan Lid, PartPlan Rubble, Vector3 Counter, bool IsFirst );

/// <param name="Sign">What asks people to wait at the Pack-a-Punch, or null.</param>
/// <param name="Added">The original map doesn't have it.</param>
sealed record MachinePlan( string Id, Perk Perk, Vector3 Counter, PartPlan Shape, PartPlan Sign = null, bool Added = false );
sealed record PowerPlan( Vector3 Counter, PartPlan Handle );
/// <param name="Wet">It comes out of water.</param>
sealed record SpawnPlan( Vector3 At, float Yaw, bool Rises, bool Wet );

/// <summary>Where the makers of a map put everything that belongs to the game itself.</summary>
sealed class MapLayout
{
	const string Door = "zombie_door", DoubleDoor = "zombie_double_door", Debris = "zombie_debris", PowerDoor = "electric_door";
	const string Window = "exterior_goal", Gun = "weapon_upgrade", Cabinet = "weapon_cabinet_use", Betty = "betty_purchase", Bowie = "bowie_upgrade";
	const string Box = "treasure_chest_use", BoxModel = "zombie_treasure_box", FirstBox = "start_chest", Vending = "zombie_vending", Upgrades = "zombie_vending_upgrade";
	const int BettyCost = 1000, BowieCost = 3000, PackCost = 5000;
	/// <summary>What people pay for is this much higher than their feet.</summary>
	const float CounterHeight = 50;
	/// <summary>Where the hinge of a box is, from its middle.</summary>
	static Vector3 LidOffset => new( 0, -12, 18 );
	const float SlideTime = 1, BridgeTime = 4;

	public BarrierPlan[] Barriers { get; private set; }
	public WindowPlan[] Windows { get; private set; }
	public WallPlan[] Walls { get; private set; }
	public BoxPlan[] Boxes { get; private set; }
	public MachinePlan[] Machines { get; private set; }
	/// <summary>Null on maps that always have power.</summary>
	public PowerPlan Power { get; private set; }
	public SpawnPlan[] Spawns { get; private set; }
	public Transform[] Starts { get; private set; }
	/// <summary>Shapes of the level that stay where they are.</summary>
	public PartPlan[] Still { get; private set; }
	/// <summary>Where someone who lies down finds a few coins, under the machines.</summary>
	public Vector3[] Coins { get; private set; } = [];
	/// <summary>Where its loudspeakers are.</summary>
	public Vector3[] Speakers { get; private set; } = [];
	/// <summary>Null on maps without teleporters.</summary>
	public TeleportPlan Teleport { get; private set; }
	/// <summary>Null on maps without a zip line.</summary>
	public ZipPlan Zip { get; private set; }
	/// <summary>Its smoke, sounds and secrets.</summary>
	public ScenePlan Life { get; private set; }
	public TrapPlan[] Traps { get; private set; } = [];
	/// <summary>Where hellhounds come from, on maps that have them.</summary>
	public Vector3[] Hounds { get; private set; } = [];
	/// <summary>The jumps of zombies, and the game's names for how to do them.</summary>
	public (Vector3 From, Vector3 To, string Move)[] Jumps { get; private set; }
	/// <summary>Guns that can come out of the box on this map.</summary>
	public string[] Prizes { get; private set; }

	/// <summary>Everything that isn't just part of the scenery.</summary>
	readonly HashSet<Dictionary<string, string>> _used = [];
	public bool IsUsed( Dictionary<string, string> thing ) => _used.Contains( thing );

	public IEnumerable<PartPlan> AllParts => Barriers.SelectMany( x => x.Parts ).Concat( Windows.SelectMany( x => x.Boards.Concat( x.Walls ) ) ).Concat( Walls.Select( x => x.Show ) )
		.Concat( Boxes.SelectMany( x => new[] { x.Base, x.Lid, x.Rubble } ) ).Concat( Machines.SelectMany( x => new[] { x.Shape, x.Sign } ) ).Append( Power?.Handle ).Concat( Teleport?.Parts ?? [] ).Concat( Traps.SelectMany( x => x.Parts ) ).Concat( Zip?.Parts ?? [] ).Concat( Life?.Parts ?? [] ).Concat( Still ).Where( x => x is not null );

	static string Get( Dictionary<string, string> thing, string key )
	{
		if ( thing.TryGetValue( key, out var value ) ) return value;
		// The makers weren't always as careful with these
		foreach ( var (name, text) in thing ) if ( name.Equals( key, StringComparison.OrdinalIgnoreCase ) ) return text;
		return null;
	}

	static string Class( Dictionary<string, string> thing ) => Get( thing, "classname" );
	static bool IsShape( Dictionary<string, string> thing ) => Class( thing ) == "script_brushmodel";
	static bool IsModel( Dictionary<string, string> thing ) => Class( thing ) == "script_model";
	static bool IsClip( Dictionary<string, string> thing ) => Get( thing, "script_noteworthy" ) == "clip" || Get( thing, "script_string" ) == "clip" || Get( thing, "targetname" )?.EndsWith( "_clip" ) == true;
	static int Cost( Dictionary<string, string> thing ) => int.TryParse( Get( thing, "zombie_cost" ), out int cost ) ? cost : 0;
	static Vector3 Counter( Dictionary<string, string> thing ) => PlaceOf( thing ).Position - Vector3.Up * CounterHeight;

	internal static Transform PlaceOf( Dictionary<string, string> thing )
	{
		var turn = Numbers( Get( thing, "angles" ) );
		return new( Numbers( Get( thing, "origin" ) ), Rotation.From( turn.x, turn.y, turn.z ) );
	}

	internal static Vector3 Numbers( string text )
	{
		var parts = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		return parts.Length < 3 ? Vector3.Zero : new( Number( parts[0] ), Number( parts[1] ), Number( parts[2] ) );
	}

	static float Number( string text ) => float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) ? value : 0;

	PartPlan Part( Dictionary<string, string> thing )
	{
		if ( thing is null ) return null;
		_used.Add( thing );
		var model = Get( thing, "model" );
		return model is ['*', .. var number] && int.TryParse( number, out int shape ) ? new( PlaceOf( thing ), shape, null ) { IsWall = IsClip( thing ) } : new( PlaceOf( thing ), -1, model );
	}

	/// <summary>
	/// Where the first map gets its machines, when the host wants some: one in the first room, two in the one behind
	/// the help door, and the best ones upstairs. They stand at walls with nothing else on them.
	/// </summary>
	/// <remarks>The spot at the wall, and where the front looks.</remarks>
	static MachinePlan[] AddedMachines =>
	[
		Add( Perk.QuickRevive, "revive", new( -154, 561, 1 ), 270, 12.5f ),
		Add( Perk.DoubleTap, "doubletap", new( 398, 993, 1 ), 270, 11 ),
		Add( Perk.SpeedCola, "sleight", new( 710, 643, 1 ), 90, 13.5f ),
		Add( Perk.Juggernog, "jugg", new( 198, 296, 145 ), 180, 19 ),
		Add( Perk.None, "packapunch", new( 542, 989, 145 ), 270, 23.5f )
	];

	/// <summary>How far from the wall those spots are, and where the sign of the Pack-a-Punch is on it.</summary>
	const float WallGap = 17;
	static Transform SignPlace => new( new Vector3( 29, 13.5f, 49.5f ), Rotation.From( 0, 180, -180 ) );

	/// <param name="deep">How far a machine reaches back from its middle.</param>
	static MachinePlan Add( Perk perk, string name, Vector3 spot, float yaw, float deep )
	{
		var front = Rotation.FromYaw( yaw );
		var place = new Transform( spot + front.Forward * (deep - WallGap), front * Rotation.FromYaw( 90 ) );
		return new( $"added_{name}", perk, place.Position, new( place, -1, $"zombie_vending_{name}" ), perk == Perk.None ? new( place.ToWorld( SignPlace ), -1, "zombie_sign_please_wait" ) : null, true );
	}

	/// <param name="readFile">Gives the game's scripts.</param>
	public static MapLayout Read( Dictionary<string, string>[] things, MapKind kind, Func<string, string> readFile )
	{
		var layout = new MapLayout();
		var named = things.Where( x => Get( x, "targetname" ) is not null ).ToLookup( x => Get( x, "targetname" ) );
		var linked = things.Where( x => Get( x, "script_linkname" ) is not null ).ToLookup( x => Get( x, "script_linkname" ) );
		IEnumerable<Dictionary<string, string>> targets( Dictionary<string, string> thing ) => Get( thing, "target" ) is { } target ? named[target] : [];
		Transform? link( Dictionary<string, string> thing ) => Get( thing, "script_linkto" ) is { } to && linked[to].FirstOrDefault( x => Class( x ) == "script_struct" ) is { } place ? PlaceOf( place ) : null;

		var barriers = things.Where( x => Get( x, "targetname" ) is Door or DoubleDoor or Debris && Get( x, "target" ) is not null ).GroupBy( x => Get( x, "target" ) )
			.Select( group =>
			{
				var first = group.First();
				bool debris = Get( first, "targetname" ) == Debris;
				var parts = named[group.Key].Where( x => IsShape( x ) || IsModel( x ) ).ToArray();
				var plans = Get( first, "targetname" ) == DoubleDoor ? layout.Swing( parts, [.. named[group.Key + "_door"].Where( IsShape )], link )
					: parts.Select( x => layout.Part( x ) with { Lift = debris && !IsClip( x ) ? link( x )?.Position : null, Open = debris || IsClip( x ) ? null : Moved( x ) } ).ToArray();
				return new BarrierPlan( group.Key, Cost( first ), debris, Get( first, "script_noteworthy" ) == PowerDoor, SlideTime, plans, group.Select( Counter ).ToArray() );
			} ).ToList();
		layout.AddOwn( barriers, named );

		var windows = named[Window].Select( goal =>
		{
			var parts = targets( goal ).ToArray();
			var boards = parts.Where( x => IsShape( x ) && !IsClip( x ) ).ToArray();
			var frame = PlaceOf( goal );
			if ( boards.Length == 0 || boards.Length > 30 ) return null;
			var inside = parts.FirstOrDefault( x => Class( x ) == "script_struct" );
			return new WindowPlan( Get( goal, "target" ), frame, boards.Average( x => frame.PointToLocal( PlaceOf( x ).Position ).x ), inside is null ? frame.PointToWorld( new Vector3( 60, 0, 0 ) ) : PlaceOf( inside ).Position,
				boards.Select( layout.Part ).ToArray(), boards.Select( x => int.TryParse( Get( x, "script_noteworthy" ), out int number ) ? number : 0 ).ToArray(), parts.Where( x => IsShape( x ) && IsClip( x ) ).Select( layout.Part ).ToArray(), kind.HasReaching );
		} ).Where( x => x is not null ).ToArray();

		var prices = ReadPrices( readFile( "maps/_zombiemode_weapons.gsc" ) );
		var walls = named[Gun].Concat( named[Cabinet] ).Concat( named[Betty] ).Concat( named[Bowie] ).Where( x => Class( x ) == "trigger_use" ).Select( ( x, i ) =>
		{
			var (ware, cost) = Get( x, "targetname" ) switch { Betty => ("mine_bouncing_betty", BettyCost), Bowie => (GunKind.BowieId, BowieCost), _ => (Get( x, "zombie_weapon_upgrade" ), Cost( x )) };
			var show = Get( x, "targetname" ) == Cabinet ? null : layout.Part( targets( x ).FirstOrDefault( IsModel ) );
			return new WallPlan( $"wall_{i}", ware, cost > 0 ? cost : prices.GetValueOrDefault( ware ?? "", 1000 ), Counter( x ), show );
		} ).Where( x => x.Ware is not null ).ToArray();

		var chests = things.Where( x => IsModel( x ) && Get( x, "model" ) == BoxModel ).ToArray();
		var boxes = named[Box].Select( x =>
		{
			if ( targets( x ).FirstOrDefault( IsModel ) is not { } lid ) return null;
			var chest = chests.MinBy( y => PlaceOf( y ).Position.Distance( PlaceOf( lid ).Position ) );
			// The first map has the box itself built into the level
			var below = chest is null ? new PartPlan( PlaceOf( lid ).ToWorld( new Transform( -LidOffset ) ), -1, null ) : layout.Part( chest );
			var rubble = things.FirstOrDefault( y => IsModel( y ) && Get( y, "script_noteworthy" ) == $"{Get( x, "script_noteworthy" )}_rubble" );
			return new BoxPlan( below, layout.Part( lid ), layout.Part( rubble ), Counter( x ), Get( x, "script_noteworthy" ) == FirstBox );
		} ).Where( x => x is not null ).ToArray();

		var machines = named[Vending].Concat( named[Upgrades] ).Select( x => new MachinePlan( Get( x, "target" ), Perks.Find( Get( x, "script_noteworthy" ) ), Counter( x ), layout.Part( targets( x ).FirstOrDefault( IsModel ) ),
			targets( x ).FirstOrDefault( IsModel ) is { } body && Get( x, "targetname" ) == Upgrades ? layout.Part( targets( body ).FirstOrDefault( IsModel ) ) : null ) )
			.Where( x => x.Shape is not null && x.Id is not null ).DistinctBy( x => x.Id ).Concat( kind.Id == "nacht_der_untoten" ? AddedMachines : [] ).ToArray();

		PowerPlan power = null;
		if ( named["use_power_switch"].Concat( named["use_master_switch"] ).FirstOrDefault() is { } lever )
		{
			var at = PlaceOf( lever ).Position;
			power = new( Counter( lever ), layout.Part( things.Where( x => IsModel( x ) && Get( x, "model" )?.Contains( "power_lever_handle" ) == true ).MinBy( x => PlaceOf( x ).Position.Distance( at ) ) ) );
		}

		var starts = named["initial_spawn_points"].Select( PlaceOf ).ToArray();
		if ( starts.Length == 0 ) starts = things.Where( x => Class( x ) == "info_player_start" ).Select( PlaceOf ).ToArray();

		var ends = things.Where( x => Class( x ) == "node_negotiation_end" ).ToArray();
		var jumps = things.Where( x => Class( x ) == "node_negotiation_begin" && Get( x, "animscript" ) is not null )
			.SelectMany( x => ends.Where( y => Get( y, "targetname" ) == Get( x, "target" ) ).Select( y => (PlaceOf( x ).Position, PlaceOf( y ).Position, Get( x, "animscript" )) ) ).ToArray();

		// Those who come out of the ground do that somewhere else than where they were put
		var spawns = things.Where( x => Class( x )?.StartsWith( "actor_axis_zombie" ) == true && Get( x, "targetname" )?.Contains( "testy" ) != true && Get( x, "script_string" ) != "riser" ).Select( x => (Thing: x, Rises: false) )
			.Concat( things.Where( x => Class( x ) == "script_struct" && Get( x, "targetname" ) is { } name && (name.EndsWith( "_rise" ) || name.EndsWith( "_rise_struct" )) ).Select( x => (Thing: x, Rises: true) ) )
			.Select( x => new SpawnPlan( PlaceOf( x.Thing ).Position, PlaceOf( x.Thing ).Rotation.Yaw(), x.Rises, Get( x.Thing, "script_noteworthy" ) == "in_water" ) ).ToArray();

		(layout.Barriers, layout.Windows, layout.Walls, layout.Boxes, layout.Machines, layout.Power) = ([.. barriers], windows, walls, boxes, machines, power);
		(layout.Starts, layout.Jumps, layout.Spawns, layout.Prizes) = (starts, jumps, spawns, ReadPrizes( readFile( $"maps/{kind.Zone}.gsc" ) ));
		// The last map only has places, and the one before it has the hounds themselves
		layout.Hounds = kind.Id switch
		{
			"der_riese" => things.Where( x => Class( x ) == "script_struct" && Get( x, "targetname" )?.EndsWith( "_spawners_dog" ) == true ).Select( x => PlaceOf( x ).Position ).ToArray(),
			"shi_no_numa" => things.Where( x => Class( x ) == "actor_zombie_dog" ).Select( x => PlaceOf( x ).Position ).ToArray(),
			_ => []
		};
		// Only the last map looks for them
		if ( kind.Id == "der_riese" ) layout.Speakers = named["pa_system"].Select( x => PlaceOf( x ).Position ).ToArray();
		if ( kind.Id == "der_riese" ) layout.Coins = things.Where( x => Get( x, "script_sound" ) == "perks_rattle" ).Select( x => PlaceOf( x ).Position ).ToArray();
		layout.Teleport = TeleportPlan.Read( named, kind.Zone, readFile, layout.Part );
		layout.Traps = TrapPlan.Read( things, kind.Id, layout.Part );
		layout.Zip = ZipPlan.Read( things, layout.Part );
		layout.Life = ScenePlan.Read( things, kind, readFile, layout.Part );
		layout.Still = things.Where( x => IsShape( x ) && !layout._used.Contains( x ) && !IsClip( x ) ).ToArray().Select( layout.Part ).ToArray();
		return layout;
	}

	/// <summary>Where a door slides to.</summary>
	static Transform? Moved( Dictionary<string, string> thing )
	{
		var at = PlaceOf( thing );
		if ( Get( thing, "script_vector" ) is { } way ) return at.WithPosition( at.Position + Numbers( way ) );
		return Get( thing, "script_angles" ) is { } turn && Numbers( turn ) is var angles ? at.WithRotation( Rotation.From( angles.x, angles.y, angles.z ) ) : null;
	}

	/// <summary>Doors with two halves turn on their hinges.</summary>
	PartPlan[] Swing( Dictionary<string, string>[] hinges, Dictionary<string, string>[] halves, Func<Dictionary<string, string>, Transform?> link )
	{
		var turns = new Dictionary<string, (Transform From, Transform To)>();
		foreach ( var hinge in hinges.Where( x => !IsClip( x ) ) )
			if ( link( hinge ) is { } to && Get( hinge, "script_noteworthy" ) is { } side ) turns[side] = (PlaceOf( hinge ), to);
		return hinges.Concat( halves ).Select( x =>
		{
			var part = Part( x );
			if ( IsClip( x ) || !turns.TryGetValue( Get( x, "script_noteworthy" ) ?? "", out var turn ) ) return part;
			return part with { Open = turn.To.ToWorld( turn.From.ToLocal( part.At ) ) };
		} ).ToArray();
	}

	/// <summary>What the script of a map moves by itself: the bridge.</summary>
	void AddOwn( List<BarrierPlan> barriers, ILookup<string, Dictionary<string, string>> named )
	{
		foreach ( var (name, turn) in new[] { ("wnuen_bridge", 90), ("warehouse_bridge", -90) } )
		{
			if ( named[name].FirstOrDefault() is not { } bridge ) continue;
			var down = PlaceOf( bridge );
			var up = down.WithRotation( Rotation.From( turn, 0, 0 ) * down.Rotation );
			var parts = named[name].Concat( named[$"{name}_coils"] ).Select( x => Part( x ) ).Select( x => x with { At = up.ToWorld( down.ToLocal( x.At ) ), Open = x.At } );
			barriers.Add( new( name, 0, false, true, BridgeTime, [.. parts, .. named[$"{name}_clip"].Select( Part )], [] ) );
		}
	}

	/// <summary>The words in quotes that calls of a function in a script begin with.</summary>
	static IEnumerable<(string Name, string After)> Calls( string script, string function )
	{
		foreach ( var line in (script ?? "").Split( '\n' ).Select( x => x.Trim() ) )
		{
			int at = line.IndexOf( function + "(" );
			if ( at < 0 || line.StartsWith( "//" ) ) continue;
			var parts = line[at..].Split( '"' );
			if ( parts.Length >= 3 ) yield return (parts[1], line[(at + function.Length + parts[1].Length + 3)..]);
		}
	}

	static Dictionary<string, int> ReadPrices( string script )
	{
		var prices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, rest) in Calls( script, "add_zombie_weapon" ) )
			if ( rest.Split( ',' ).Skip( 1 ).Select( x => x.Trim( ' ', '\t', ')', ';' ) ).FirstOrDefault( x => int.TryParse( x, out _ ) ) is { } price ) prices.TryAdd( name, int.Parse( price ) );
		return prices;
	}

	static string[] ReadPrizes( string script ) => Calls( script, "include_weapon" ).Where( x => !x.After.Contains( "false" ) ).Select( x => x.Name ).ToArray();
}

namespace IWEngine.WorldAtWar;

/// <summary>The cage in the swamp that goes from the balcony down to a hut and back.</summary>
/// <param name="Way">Where the cage passes on its way down, one point after another.</param>
/// <param name="Spots">Where its riders stand, up at the balcony.</param>
/// <param name="Inside">Whoever is in this shape comes along.</param>
/// <param name="Reach">The cage hits whatever is in this one while it goes.</param>
/// <param name="Start">Zombies in here don't survive when it leaves.</param>
sealed record ZipPlan( Vector3[] Way, Vector3[] Spots, PartPlan Inside, PartPlan Reach, PartPlan Start )
{
	const string Buy = "zipline_buy_trigger";
	const float CounterHeight = 50;
	const int MostSteps = 100;

	public string[] Doors { get; init; }
	public PartPlan Cage { get; init; }
	/// <summary>Walls that nobody sees, around those who ride.</summary>
	public PartPlan[] Walls { get; init; }
	public PartPlan Handle { get; init; }
	public PartPlan HandleBox { get; init; }
	public PartPlan[] Pulleys { get; init; }
	/// <summary>The gate at the balcony, and what keeps zombies there while the cage is away.</summary>
	public PartPlan Gate { get; init; }
	public PartPlan Edge { get; init; }
	public LeverPlan Lever { get; init; }
	public Vector3 GateCounter { get; init; }
	public Vector3 CageCounter { get; init; }
	public Vector3 Switch { get; init; }
	public (string Loop, string Start, Vector3 At)[] Wheels { get; init; }
	public (string Sound, Vector3 At)[] Ropes { get; init; }

	public IEnumerable<PartPlan> Parts => Walls.Concat( Pulleys ).Concat( [Cage, Handle, HandleBox, Gate, Edge, Lever.Handle] ).Where( x => x is not null );

	/// <summary>Null for maps without one.</summary>
	/// <param name="part">Takes something out of the scenery.</param>
	public static ZipPlan Read( Dictionary<string, string>[] things, Func<Dictionary<string, string>, PartPlan> part )
	{
		string get( Dictionary<string, string> thing, string key ) => thing?.GetValueOrDefault( key );
		var named = things.Where( x => x.ContainsKey( "targetname" ) ).ToLookup( x => x["targetname"] );
		Dictionary<string, string> first( string name ) => name is null ? null : named[name].FirstOrDefault();
		static Vector3 place( Dictionary<string, string> thing ) => thing is null ? Vector3.Zero : MapLayout.PlaceOf( thing ).Position;
		if ( first( "zipline" ) is not { } cage || first( "zip_lever" ) is not { } lever ) return null;

		// One thing leads to the next: a place to stand, the inside, what hits people, where it starts and the way
		var spots = named[get( cage, "target" ) ?? ""].ToArray();
		var inside = first( get( spots.FirstOrDefault( x => get( x, "script_noteworthy" ) == "main_spot" ), "target" ) );
		var reach = first( get( inside, "target" ) );
		var start = first( get( reach, "target" ) );
		if ( first( get( start, "target" ) ) is not { } node ) return null;
		var way = new List<Vector3>();
		for ( ; node is not null && way.Count < MostSteps; node = first( get( node, "target" ) ) ) way.Add( place( node ) );
		if ( way.Count < 2 ) return null;

		var from = things.FirstOrDefault( x => get( x, "targetname" ) == Buy && get( x, "script_noteworthy" ) == "nonstatic" );
		return new( [.. way], spots.Select( place ).ToArray(), part( inside ), part( reach ), part( start ) )
		{
			Doors = things.Where( x => get( x, "script_flag" ) == "ne_magic_box" && x.ContainsKey( "target" ) ).Select( x => x["target"] ).Distinct().ToArray(),
			Cage = part( cage ),
			Walls = named["zip_temp_clip"].Select( part ).ToArray(),
			Handle = part( first( "zip_handle" ) ),
			HandleBox = part( first( "zip_handle_box" ) ),
			Pulleys = named["zip_pulley"].Select( part ).ToArray(),
			Gate = part( first( "zipline_blocker" ) ),
			Edge = part( first( "zipline_ai_blocker" ) ),
			Lever = new( place( first( "zip_lever_trigger" ) ) - Vector3.Up * CounterHeight, part( lever ), MapLayout.Numbers( get( lever, "angles" ) ), 180 ),
			GateCounter = place( first( "zipline_deactivated_hint_trigger" ) ) - Vector3.Up * CounterHeight,
			CageCounter = place( from ) - Vector3.Up * CounterHeight,
			Switch = place( first( "zip_line_switch" ) ),
			Wheels = named["zip_line_wheel"].Select( x => (get( x, "script_sound" ), get( x, "script_label" ), place( x )) ).ToArray(),
			Ropes = named["zip_line_rope"].Where( x => x.ContainsKey( "script_sound" ) ).Select( x => (x["script_sound"], place( x )) ).ToArray()
		};
	}
}

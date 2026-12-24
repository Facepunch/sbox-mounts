using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A hidden song, for those who find everything that belongs to it.</summary>
/// <param name="Needed">How many of the spots it takes.</param>
/// <param name="Length">Seconds until it's over.</param>
/// <param name="IsLow">People have to lie down for these, and the later ones only count after the first two.</param>
sealed record SongPlan( string Id, string Sound, float Length, int Needed, bool IsLow, Vector3[] Spots, Vector3[] LaterSpots )
{
	public Vector3[] All => [.. Spots, .. LaterSpots];
}

/// <summary>Tubes that show a number, which only the dead can change.</summary>
/// <param name="Models">One for each digit.</param>
sealed record TubePlan( string Model, Transform At );

/// <summary>Water that takes whoever jumps in to somewhere else, once both fountains are broken.</summary>
/// <param name="Other">What is in the way at the other fountain, by its barrier.</param>
/// <param name="Solid">What it takes explosives to break.</param>
sealed record FountainPlan( string Other, BBox Solid, Volume Water, Transform[] Ends );

// Small things that aren't on any sign
sealed partial class MapLayout
{
	const string TubeName = "nixie_tube_", WaterName = "maze_fountain_water";
	internal const string MazeFountain = "maze_fountain_start", TownFountain = "sloth_fountain_start";

	public SongPlan[] Songs { get; private init; } = [];
	public TubePlan[] Tubes { get; private init; } = [];
	/// <summary>Where people can leave points for later, and get them back.</summary>
	public Vector3[] Deposits { get; private init; } = [];
	public Vector3[] Withdrawals { get; private init; } = [];
	/// <summary>Where someone can leave a gun.</summary>
	public Vector3[] Lockers { get; private init; } = [];
	public FountainPlan Fountain { get; private init; }

	public MannequinPlan[] Mannequins { get; private init; } = [];
	/// <summary>Things that turn with every kill.</summary>
	public (HandKind Kind, string Model, Transform At)[] Hands { get; private init; } = [];

	static bool IsMannequin( Dictionary<string, string> entity ) => Get( entity, "destructibledef" ).Contains( "male_" );
	static (HandKind, string)[] HandNames => [(HandKind.Ones, "counter_ones"), (HandKind.Tens, "counter_tens"), (HandKind.Clock, "clock_min_hand")];

	static SongPlan Song( string sound, float length, params Vector3[] spots ) => new( sound, sound, length, spots.Length, false, spots, [] );

	/// <summary>Those are only in the scripts, not on the map.</summary>
	static SongPlan[] SongsOf( MapKind kind )
	{
		const string usual = "mus_zmb_secret_song";
		if ( !CanBuild( kind ) && kind.Id != "zm_nuked" ) return [];
		return kind.Id switch
		{
			"zm_nuked" => [Song( "zmb_nuked_song_2", 60, new( -1998, 632, -48 ), new( -80, 35, -18 ), new( 617, 313, 152 ) )],
			"zm_transit" => [Song( usual, 285, new( -7562, 4570, -19 ), new( 7914, -6557, 269 ), new( 1864, -7, -19 ) )],
			"zm_highrise" => [Song( usual, 190, new( 2724, 300, 1347 ), new( 2639, 1831, 1359 ), new( 1230, 1846, 3249 ) )],
			"zm_buried" => [Song( usual, 363, new( -1215.6f, -500, 291.9f ), new( 552, -342.8f, 27.4f ), new( 2827.3f, 306.5f, 92.8f ) )],
			"zm_tomb" => [Song( usual, 310, new( 2682.2f, 4456.2f, -302.4f ), new( 721, -87.7f, 286 ), new( -674, 2536.7f, -112.5f ) ),
				new( "115", "mus_zmb_secret_song_aether", 135, 3, true, [new( 2168, 4617, -289 ), new( 2170, 4953, -289 )], [new( -2459, 176, 243 ), new( -2792, 175, 243 )] )],
			_ => []
		};
	}

	static (Vector3[] In, Vector3[] Out, Vector3[] Lockers) BanksOf( MapKind kind, ILookup<string, Dictionary<string, string>> named ) => !CanBuild( kind ) ? ([], [], []) : kind.Id switch
	{
		"zm_transit" => ([new( 588, 402, 6 )], [new( 588, 496, 6 )], [new( 8236, -6844, 144 )]),
		"zm_highrise" => ([new( 2247, 553, 1326 )], [new( 2280, 611, 1330 )], [new( 2159, 610, 1343 )]),
		_ => (named["bank_deposit"].Select( Point ).ToArray(), named["bank_withdraw"].Select( Point ).ToArray(), named["weapons_locker"].Select( Point ).ToArray())
	};

	static TubePlan[] FindTubes( ILookup<string, Dictionary<string, string>> named ) => Enumerable.Range( 1, 3 ).SelectMany( x => named[TubeName + x].Take( 1 ) ).Select( x => new TubePlan( Get( x, "model" ), Place( x ) ) ).ToArray();

	static FountainPlan FindFountain( ZoneClip clip, ILookup<string, Dictionary<string, string>> named )
	{
		if ( named["maze_fountain_trigger"].FirstOrDefault() is not { } solid || VolumeOf( clip, solid ) is not { } hit ) return null;
		if ( named[$"{WaterName}_trigger"].FirstOrDefault() is not { } water || VolumeOf( clip, water ) is not { } space ) return null;
		var other = named[GiantDebris].FirstOrDefault( x => Get( x, "script_noteworthy" ) == "courtyard_fountain" );
		return new( Get( other, "target" ), hit.Bounds, space, named["fountain_transport_end_location"].Select( Place ).ToArray() );
	}
}

namespace IWEngine.ModernWarfare2;

/// <summary>One step of the game's ladder.</summary>
/// <param name="Number">What people call its level, from 1.</param>
/// <param name="From">The points it takes to get there.</param>
/// <param name="Next">How many more it takes to leave it.</param>
sealed record Rank( int Number, string Title, string Short, int From, int Next );

/// <summary>One step of something to do for points.</summary>
/// <param name="Key">What all of its steps have in common.</param>
/// <param name="Step">Which one it is, from 1.</param>
/// <param name="List">Which list it's on, see <see cref="TaskList"/>.</param>
/// <param name="Need">How much has to be done, together with the steps before.</param>
/// <param name="Scale">How much of that makes one in what people read.</param>
sealed record Challenge( string Key, int Step, string List, int Need, int Scale, int Points, string Title, string About )
{
	/// <summary>There's nothing in a match that it could be done with.</summary>
	static string[] Out => ["ch_vandalism", "ch_carbomb", "ch_teamplayer_hc", "ch_mvp_thc", "ch_infected", "ch_plague"];
	public bool Works => !Out.Contains( Key );
	/// <summary>The name that the unlock table knows this step by.</summary>
	public string Name => Step == 1 ? Key : $"{Key}_{Step}";
}

/// <summary>One of the lists of challenges. Every gun has its own.</summary>
/// <param name="Gun">The gun it's about, or null.</param>
sealed record TaskList( string Id, string Title, string Gun );

/// <summary>What it takes to have something.</summary>
/// <param name="Level">From which level on.</param>
/// <param name="Task">The challenge that has to be done for it, or null.</param>
sealed record Unlock( string Name, string Type, int Level, string Task );

/// <summary>The game's own tables of ranks, of what opens with them, and of what there is to do.</summary>
static class Ranks
{
	/// <summary>What the points are for. Challenges begin at the first, own classes at the next, and own killstreaks at the last.</summary>
	public const string ChallengeFeature = "challenges", ClassFeature = "cac", StreakFeature = "cas", TitleFeature = "playercard_title", IconFeature = "playercard_icon";
	const int Never = 9999, FeetInMile = 5280;
	const string Prestigious = "pr_";
	public const int MostPrestige = 10;

	static string[][] _source;
	static Rank[] _all = [];
	static Challenge[] _challenges = [];
	static ILookup<string, Challenge> _steps = Array.Empty<Challenge>().ToLookup( x => x.Key );
	static TaskList[] _lists = [];
	static Dictionary<string, Unlock> _unlocks = [];
	static Dictionary<int, string[]> _icons = [];
	static string[] _shields = [];

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	static void Read()
	{
		if ( Mount?.TableOf( "mp/ranktable.csv" ) is not { } table || table == _source ) return;
		_source = table;
		string words( string name, string otherwise = "" ) => Mount.TextOf( name ) is { Length: > 0 } text ? text.Trim() : otherwise;
		IEnumerable<string[]> rows( string name ) => (Mount.TableOf( name ) ?? []).Select( x => x.Select( y => y.Trim() ).ToArray() );
		_all = table.Where( x => x.Length > 7 && int.TryParse( x[0], out _ ) ).Select( x => new Rank( x[0].ToInt() + 1, words( x[5], x[1] ).Replace( "&&1", "" ).Trim(), words( x[4], x[1] ), x[2].ToInt(), x[3].ToInt() ) ).OrderBy( x => x.Number ).ToArray();
		_icons = rows( "mp/rankicontable.csv" ).Where( x => x.Length > 2 && int.TryParse( x[0], out _ ) ).DistinctBy( x => x[0] ).ToDictionary( x => x[0].ToInt(), x => x );
		_unlocks = rows( "mp/unlocktable.csv" ).Where( x => x.Length > 3 && x[0] != "" ).GroupBy( x => x[0], StringComparer.OrdinalIgnoreCase )
			.ToDictionary( x => x.Key, x => x.First() is var y && y[2].ToInt() is var level ? new Unlock( y[0], y[1], level >= Never ? Never : level + 1, y[3] is "" ? null : y[3] ) : null, StringComparer.OrdinalIgnoreCase );

		var lists = new List<TaskList>();
		var listOf = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var row in rows( "mp/challengetable.csv" ).Where( x => x.Length > 4 && x[4].StartsWith( "mp/challenges/", StringComparison.OrdinalIgnoreCase ) ) )
		{
			var gun = row.ElementAtOrDefault( 6 ) is { Length: > 0 } name and not "#" ? name : null;
			bool any = false;
			foreach ( var task in rows( row[4] ).Where( x => x.Length > 0 && (x[0].StartsWith( "ch_" ) || x[0].StartsWith( Prestigious )) ) ) any |= listOf.TryAdd( task[0], row[0] );
			if ( any ) lists.Add( new( row[0], words( row[1], row[1] ), gun ) );
		}
		_lists = lists.ToArray();

		_challenges = rows( "mp/allchallengestable.csv" ).Where( x => x.Length > 7 && listOf.ContainsKey( x[0] ) ).SelectMany( x => Enumerable.Range( 0, (x.Length - 6) / 2 ).Select( step => (Step: step + 1, Need: x[6 + step * 2].ToInt(), Points: x[7 + step * 2].ToInt()) ).TakeWhile( y => y.Need > 0 ).Select( y =>
		{
			var about = words( x[2], x[2] );
			int scale = about.Contains( "&&1" ) && x[2].Contains( "MILE" ) && y.Need >= FeetInMile ? FeetInMile : 1;
			bool more = x.Length > 8 && x[8].ToInt() > 0;
			// The number of the step comes after the name
			var step = more ? words( $"{x[3]}_{y.Step}" ) : "";
			return new Challenge( x[0], y.Step, listOf[x[0]], y.Need, scale, y.Points, $"{words( x[1], x[1] )}{step}".Trim(), about.Replace( "&&1", (y.Need / scale).ToString() ) );
		} ) ).ToArray();
		_steps = _challenges.ToLookup( x => x.Key, StringComparer.OrdinalIgnoreCase );
	}

	public static Rank[] All { get { Read(); return _all; } }
	public static Challenge[] Challenges { get { Read(); return _challenges; } }
	public static TaskList[] Lists { get { Read(); return _lists; } }
	public static IEnumerable<Unlock> Unlocks { get { Read(); return _unlocks.Values; } }
	public static int Most => All.Length;

	public static Challenge[] StepsOf( string key ) { Read(); return key is null ? [] : _steps[key].ToArray(); }

	/// <summary>The challenge behind a name in the unlock table, as it can have the number of a step at its end.</summary>
	public static Challenge TaskOf( string name )
	{
		if ( name is null ) return null;
		if ( StepsOf( name ) is { Length: > 0 } first ) return first[0];
		return name.LastIndexOf( '_' ) is > 0 and var cut && int.TryParse( name[(cut + 1)..], out int step ) ? StepsOf( name[..cut] ).FirstOrDefault( x => x.Step == step ) : null;
	}

	/// <summary>The one that so many points are good for.</summary>
	public static Rank Of( int points ) => All.LastOrDefault( x => x.From <= points ) ?? All.FirstOrDefault();
	public static Rank Get( int number ) => All.ElementAtOrDefault( Math.Clamp( number, 1, Math.Max( 1, Most ) ) - 1 );
	/// <summary>Those who started over have other pictures than everyone else.</summary>
	public static string IconOf( int level, int prestige )
	{
		Read();
		return _icons.TryGetValue( Math.Clamp( level, 1, Math.Max( 1, Most ) ) - 1, out var row ) ? row.ElementAtOrDefault( 1 + Math.Clamp( prestige, 0, MostPrestige ) ) : null;
	}

	public static Unlock UnlockOf( string what ) { Read(); return what is null ? null : _unlocks.GetValueOrDefault( what ); }
	/// <summary>Whether anyone can ever have it. The game's files have things that were left out of it.</summary>
	public static bool CanOpen( string what ) => UnlockOf( what ) is not { Level: Never };
	/// <summary>The level that something opens at, or 1 when everyone has it.</summary>
	public static int LevelFor( string what ) => UnlockOf( what )?.Level ?? 1;
	/// <summary>Everything that comes with a level alone.</summary>
	public static IEnumerable<Unlock> OpenedAt( int level ) => Unlocks.Where( x => x.Level == level && x.Task is null );
}

namespace ModernWarfare;

/// <summary>One step of the game's ladder.</summary>
/// <param name="Number">What people call its level, from 1.</param>
/// <param name="From">The points it takes to get there.</param>
/// <param name="Next">How many more it takes to leave it.</param>
/// <param name="Opens">The guns, perks and features that come with it, and attachments as "m4 gl".</param>
sealed record Rank( int Number, string Title, string Short, int From, int Next, string Icon, string[] Opens );

/// <summary>Something to do for points. Those for a gun come with an attachment or a colour.</summary>
/// <param name="Key">What all of its steps have in common.</param>
/// <param name="Tier">Which list it's on, from 1.</param>
/// <param name="Letter">Which part of that list, as they don't all open at once.</param>
/// <param name="Gun">The gun it's about, or null.</param>
/// <param name="Heads">Only hits in the head count.</param>
/// <param name="Need">How much has to be done, together with the steps before.</param>
/// <param name="Scale">How much of that makes one in what people read.</param>
/// <param name="Opens">Such as "mp5 reflex", or null.</param>
sealed record Challenge( string Id, string Key, int Tier, string Letter, string Gun, bool Heads, int From, int Need, int Scale, int Points, string Title, string About, string Opens, string OpensTitle )
{
	/// <summary>There's nothing in a match that it could be done with: no cars that blow up, no throwing back, no guns on tripods and none of the other game modes.</summary>
	static string[] Out => ["ch_vandalism", "ch_carbomb", "ch_hotpotato", "ch_mgmaster", "ch_victor_sd", "ch_teamplayer_hc", "ch_victor_sab", "ch_mvp_thc", "ch_bombdown", "ch_bombdefender", "ch_bombplanter", "ch_hero", "ch_lastmanstanding"];

	public bool Works => !Out.Contains( Key );
}

/// <summary>One of the lists of challenges.</summary>
sealed record Tier( int Number, string Title, string About, string Locked );

/// <summary>The game's own tables of ranks, of what opens with them, and of what to do with each gun.</summary>
static class Ranks
{
	const string RankFile = "mp/ranktable.csv", ChallengeFile = "mp/challengetable_tier{0}.csv", Marksman = "ch_marksman_", Expert = "ch_expert_";
	const string TierFile = "mp/challengetable.csv";
	/// <summary>So many of the lists are about guns.</summary>
	public const int GunTiers = 5;
	/// <summary>What the points are for. Challenges begin at this feature, and own classes at the other.</summary>
	public const string ChallengeFeature = "feature_challenges", ClassFeature = "feature_cac";

	static string[][] _source;
	static Rank[] _all = [];
	static Challenge[] _challenges = [];
	static Tier[] _tiers = [];
	static Dictionary<string, int> _levels = [];

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	static void Read()
	{
		if ( Mount?.TableOf( RankFile ) is not { } table || table == _source ) return;
		_source = table;
		string words( string name, string otherwise ) => Mount.TextOf( name ) is { Length: > 0 } text ? text : otherwise;
		_all = table.Where( x => x.Length > 9 && int.TryParse( x[0], out _ ) ).Select( x =>
		{
			string cell( int at ) => at < x.Length ? x[at].Trim() : "";
			var opens = new[] { cell( 8 ), cell( 9 ), cell( 10 ), cell( 11 ), cell( 12 ), cell( 15 ) }.SelectMany( y => y.Split( ';' ) ).Select( y => y.Trim() ).Where( y => y != "" ).ToArray();
			return new Rank( cell( 0 ).ToInt() + 1, words( cell( 5 ), cell( 1 ) ), words( cell( 4 ), cell( 1 ) ), cell( 2 ).ToInt(), cell( 3 ).ToInt(), cell( 6 ), opens );
		} ).OrderBy( x => x.Number ).ToArray();
		_levels = _all.SelectMany( x => x.Opens.Select( y => (Name: y, x.Number) ) ).GroupBy( x => x.Name, StringComparer.OrdinalIgnoreCase ).ToDictionary( x => x.Key, x => x.Min( y => y.Number ), StringComparer.OrdinalIgnoreCase );
		_tiers = (Mount.TableOf( TierFile ) ?? []).Where( x => x.Length > 3 && int.TryParse( x[0], out _ ) ).Select( x => new Tier( x[0].ToInt(), words( x[1], x[1] ), words( x[2], x[1] ), words( x[3], "" ) ) ).ToArray();
		_challenges = _tiers.SelectMany( tier =>
		{
			string letter = "";
			return (Mount.TableOf( string.Format( ChallengeFile, tier.Number ) ) ?? []).Where( x => x.Length > 13 && x[7].StartsWith( "ch_" ) ).Select( x =>
			{
				// Only the first step has it
				if ( x[1] != "" ) letter = x.ElementAtOrDefault( 14 )?.Trim() ?? "";
				var key = x[7];
				if ( key.LastIndexOf( '_' ) is > 0 and var cut && int.TryParse( key[(cut + 1)..], out _ ) ) key = key[..cut];
				bool guns = tier.Number <= GunTiers, heads = guns && key.StartsWith( Expert );
				return new Challenge( x[7], key, tier.Number, letter, guns ? key[(heads ? Expert : Marksman).Length..] : null, heads, x[5].ToInt(), x[4].ToInt(), Math.Max( 1, x.ElementAtOrDefault( 15 ).ToInt( 1 ) ), x[10].ToInt(),
					words( x[8], x[7] ), words( x[9], "" ), x[13] is { Length: > 0 } opens ? opens : x[12] is { Length: > 0 } camo ? camo : null, x[11] is { Length: > 0 } ? words( x[11], "" ) : "" );
			} ).ToArray();
		} ).ToArray();
	}

	public static Rank[] All { get { Read(); return _all; } }
	public static Challenge[] Challenges { get { Read(); return _challenges; } }
	public static Tier[] Tiers { get { Read(); return _tiers; } }
	public static int Most => All.Length;

	/// <summary>The level that a challenge opens at.</summary>
	public static int LevelFor( Challenge what )
	{
		Read();
		int level = _levels.TryGetValue( what.Key, out int own ) || _levels.TryGetValue( $"{what.Key}_1", out own ) || _levels.TryGetValue( $"tier_{what.Tier}_{what.Letter}", out own ) ? own : 1;
		return Math.Max( Math.Max( level, _levels.GetValueOrDefault( ChallengeFeature, 1 ) ), what.Gun is { } gun ? _levels.GetValueOrDefault( gun, 1 ) : 1 );
	}

	/// <summary>The one that so many points are good for.</summary>
	public static Rank Of( int points ) => All.LastOrDefault( x => x.From <= points ) ?? All.FirstOrDefault();
	public static Rank Get( int number ) => All.ElementAtOrDefault( Math.Clamp( number, 1, Math.Max( 1, Most ) ) - 1 );

	/// <summary>The level that something opens at, or 1 when everyone has it.</summary>
	public static int LevelFor( string what )
	{
		Read();
		return _levels.GetValueOrDefault( what ?? "", 1 );
	}

	/// <summary>What has to be done for an attachment, or null.</summary>
	public static Challenge ChallengeFor( string gun, string extra )
	{
		var wanted = $"{gun} {extra}";
		return Challenges.FirstOrDefault( x => string.Equals( x.Opens, wanted, StringComparison.OrdinalIgnoreCase ) );
	}
}

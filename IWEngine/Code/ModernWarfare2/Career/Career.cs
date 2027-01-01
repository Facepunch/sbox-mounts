namespace IWEngine.ModernWarfare2;

/// <summary>How far this player has come in the game, kept on their own computer.</summary>
static class Career
{
	const string File = "mw2_career.txt";
	const float SaveWait = 4;
	/// <summary>Everyone has five classes of their own, and one more each time that they start over.</summary>
	const int FirstClasses = 5;
	public const int MostClasses = 10;
	const string DefaultTitle = "cardtitle_default", DefaultIcon = "cardicon_default";

	static bool _read, _changed;
	static RealTimeSince _sinceSave = 0;
	static int _points, _prestige;
	static string _title = DefaultTitle, _icon = DefaultIcon;
	static readonly Dictionary<string, int> _deeds = new( StringComparer.OrdinalIgnoreCase );
	static readonly string[] _classes = new string[MostClasses], _names = new string[MostClasses];
	static readonly HashSet<string> _bought = [];
	static string[] _streaks = Streak.First;

	public static int Points { get { Read(); return _points; } }
	public static int Prestige { get { Read(); return _prestige; } }
	public static Rank Rank => Ranks.Of( Points );
	public static int Level => Rank?.Number ?? 1;
	public static string Icon => Ranks.IconOf( Level, Prestige );
	public static int OwnClasses => Math.Min( MostClasses, FirstClasses + Prestige );

	static void Read()
	{
		if ( _read ) return;
		_read = true;
		if ( !FileSystem.Data.FileExists( File ) ) return;
		foreach ( var line in FileSystem.Data.ReadAllText( File ).Split( '\n' ).Select( x => x.Trim().Split( ' ' ) ).Where( x => x.Length > 1 ) )
			switch ( line[0] )
			{
				case "points": _points = Math.Max( 0, line[1].ToInt() ); break;
				case "prestige": _prestige = Math.Clamp( line[1].ToInt(), 0, Ranks.MostPrestige ); break;
				case "title": _title = line[1]; break;
				case "icon": _icon = line[1]; break;
				case "bought": _bought.Add( line[1] ); break;
				case "streaks": _streaks = line[1].Split( ',' ); break;
				case "deed" when line.Length > 2: _deeds[line[1]] = line[2].ToInt(); break;
				case "name" when line.Length > 2 && line[1].ToInt( -1 ) is >= 0 and < MostClasses and var which: _names[which] = string.Join( ' ', line.Skip( 2 ) ); break;
				case "class" when line.Length > 2 && line[1].ToInt( -1 ) is >= 0 and < MostClasses and var number: _classes[number] = line[2]; break;
			}
	}

	/// <summary>Write it down, but not after every single shot.</summary>
	public static void Save( bool now = false )
	{
		if ( !_changed || !now && _sinceSave < SaveWait ) return;
		(_changed, _sinceSave) = (false, 0);
		FileSystem.Data.WriteAllText( File, string.Join( '\n', new[] { $"points {_points}", $"prestige {_prestige}", $"title {_title}", $"icon {_icon}", $"streaks {string.Join( ',', _streaks )}" }
			.Concat( _bought.Select( x => $"bought {x}" ) ).Concat( _deeds.Select( x => $"deed {x.Key} {x.Value}" ) )
			.Concat( _classes.Select( ( x, i ) => (x, i) ).Where( x => x.x is not null ).Select( x => $"class {x.i} {x.x}" ) )
			.Concat( _names.Select( ( x, i ) => (x, i) ).Where( x => x.x is not null ).Select( x => $"name {x.i} {x.x}" ) ) ) );
	}

	/// <summary>Get points.</summary>
	/// <returns>The ranks that were reached with them.</returns>
	public static Rank[] Earn( int points )
	{
		int before = Level;
		if ( Ranks.Most == 0 || points <= 0 ) return [];
		var last = Ranks.Get( Ranks.Most );
		_points = Math.Min( _points + points, last.From + last.Next );
		_changed = true;
		return Ranks.All.Where( x => x.Number > before && x.Number <= Level ).ToArray();
	}

	// Starting over

	public static bool CanPrestige => Level >= Ranks.Most && Ranks.Most > 0 && Prestige < Ranks.MostPrestige;

	/// <summary>Give up everything but titles and emblems for a new sign of rank and one more class.</summary>
	public static void StartOver()
	{
		if ( !CanPrestige ) return;
		(_points, _prestige, _streaks, _changed) = (0, _prestige + 1, Streak.First, true);
		_bought.Clear();
		// Titles and emblems stay, as the game remembers what they were for
		foreach ( var what in Ranks.Unlocks.Where( x => x.Type is "title" or "icon" && x.Task is not null && IsOpen( x.Name ) ).ToArray() ) _bought.Add( what.Name );
		foreach ( var key in _deeds.Keys.Where( x => !x.StartsWith( "pr_" ) && x != "ch_prestige" ).ToArray() ) _deeds.Remove( key );
		for ( int i = 0; i < MostClasses; i++ ) _classes[i] = null;
		Save( true );
	}

	// Challenges

	public static int Done( Challenge what )
	{
		Read();
		return _deeds.GetValueOrDefault( what.Key );
	}

	public static bool IsDone( Challenge what ) => Done( what ) >= what.Need;

	/// <summary>Did something that there's a challenge for.</summary>
	/// <returns>The steps of it that are done with that.</returns>
	public static Challenge[] Did( string key, int count = 1 )
	{
		Read();
		var steps = Ranks.StepsOf( key );
		if ( steps.Length == 0 || !IsOpen( steps[0] ) ) return [];
		int before = _deeds.GetValueOrDefault( key ), most = steps[^1].Need;
		if ( before >= most ) return [];
		int now = _deeds[key] = Math.Min( most, before + count );
		_changed = true;
		return steps.Where( x => x.Need > before && x.Need <= now ).ToArray();
	}

	/// <summary>Killed someone with a gun, or with something on it.</summary>
	/// <param name="extras">What was on it, and "gl" or "shotgun" when that was what did it.</param>
	public static Challenge[] Count( string gun, string[] extras, bool head )
	{
		if ( !IsOpen( Ranks.ChallengeFeature ) ) return [];
		var done = new List<Challenge>( Did( $"ch_marksman_{gun}" ) );
		if ( head ) done.AddRange( Did( $"ch_expert_{gun}" ) );
		foreach ( var extra in extras ) done.AddRange( Did( $"ch_{gun}_{extra}" ) );
		if ( Prestige > 0 )
		{
			done.AddRange( Did( $"pr_marksman_{gun}" ) );
			if ( head ) done.AddRange( Did( $"pr_expert_{gun}" ) );
		}
		// The last one is for having everything that fits on it
		if ( Ranks.StepsOf( $"ch_{gun}_mastery" ).FirstOrDefault() is { } mastery && Done( mastery ) is var had && Math.Min( mastery.Need, Kit.ExtrasOf( gun ).Count( x => x != Kit.None && IsOpen( gun, x ) ) ) is var has && has > had ) done.AddRange( Did( mastery.Key, has - had ) );
		return done.ToArray();
	}

	public static bool IsOpen( Challenge what ) => Match.EverythingOpen || (what.Key.StartsWith( "pr_" ) ? Prestige > 0 : IsOpen( Ranks.ChallengeFeature )) && Level >= Ranks.LevelFor( what.Key ) && (Ranks.Lists.FirstOrDefault( x => x.Id == what.List )?.Gun is not { } gun || Level >= Ranks.LevelFor( gun ));

	// What is open

	/// <summary>Whether a gun, perk or feature can be had by now.</summary>
	public static bool IsOpen( string what )
	{
		Read();
		if ( _bought.Contains( what ?? "" ) || Ranks.UnlockOf( what ) is not { } unlock ) return true;
		if ( Match.EverythingOpen && Ranks.CanOpen( what ) ) return true;
		return Level >= unlock.Level && (unlock.Task is null || Ranks.TaskOf( unlock.Task ) is { } task && IsDone( task ));
	}

	/// <summary>Whether an attachment or a colour can be had for a gun by now.</summary>
	public static bool IsOpen( string gun, string extra ) => extra == Kit.None || IsOpen( $"{gun} {extra}" );

	/// <summary>What still has to be done for something that isn't open.</summary>
	public static string Missing( string what )
	{
		if ( Ranks.UnlockOf( what ) is not { } unlock ) return "";
		if ( Level < unlock.Level ) return $"Unlocked at level {unlock.Level}.";
		return Ranks.TaskOf( unlock.Task ) is { } task ? $"{task.Title}\n{task.About} ({Math.Min( Done( task ), task.Need ) / task.Scale} / {task.Need / task.Scale})" : "";
	}
	public static string Missing( string gun, string extra ) => Missing( $"{gun} {extra}" );

	// Killstreaks. Some levels come with something to pay for one more with

	public static int Tokens => Enumerable.Range( 1, 12 ).Count( x => Level >= Ranks.LevelFor( $"token_{x}" ) ) - _bought.Count( x => x.StartsWith( "streak_" ) );
	public static bool HasStreak( string id ) { Read(); return Match.EverythingOpen || Streak.First.Contains( id ) || _bought.Contains( $"streak_{id}" ); }
	public static void Buy( string id )
	{
		if ( HasStreak( id ) || Tokens < 1 ) return;
		_bought.Add( $"streak_{id}" );
		_changed = true;
		Save( true );
	}

	/// <summary>The three that this player wants, whatever class they are. No two of them can take the same kills.</summary>
	public static string[] Streaks
	{
		get
		{
			Read();
			var own = IsOpen( Ranks.StreakFeature ) ? _streaks : Streak.First;
			return own.Select( Streak.Get ).Where( x => x is not null && HasStreak( x.Id ) ).DistinctBy( x => x.Kills ).OrderBy( x => x.Kills ).Take( Streak.Slots ).Select( x => x.Id ).ToArray();
		}
	}

	/// <summary>Take one or leave it.</summary>
	/// <returns>Whether there was room for it.</returns>
	public static bool Toggle( string id )
	{
		var now = Streaks.ToList();
		if ( !now.Remove( id ) )
		{
			if ( now.Count >= Streak.Slots || !HasStreak( id ) || now.Any( x => Streak.Get( x )?.Kills == Streak.Get( id )?.Kills ) ) return false;
			now.Add( id );
		}
		_streaks = now.Count > 0 ? now.ToArray() : [Kit.None];
		_changed = true;
		Save( true );
		return true;
	}

	// The card that others see

	public static string Title { get { Read(); return _title; } set { (_title, _changed) = (value, true); Save( true ); } }
	public static string Emblem { get { Read(); return _icon; } set { (_icon, _changed) = (value, true); Save( true ); } }

	// Classes

	/// <summary>One of the player's own classes.</summary>
	public static Kit ClassOf( int number )
	{
		Read();
		return _classes.ElementAtOrDefault( number ) is { } text ? Kit.Read( text ) : Kit.Standard( Kit.FirstOwn + number % 5 );
	}

	/// <summary>What the player calls it, or null.</summary>
	public static string NameOf( int number )
	{
		Read();
		return _names.ElementAtOrDefault( number );
	}

	public static void SetName( int number, string name )
	{
		Read();
		_names[number] = string.IsNullOrWhiteSpace( name ) ? null : name;
		_changed = true;
	}

	public static void SetClass( int number, Kit kit )
	{
		Read();
		_classes[number] = kit.Text;
		_changed = true;
	}
}

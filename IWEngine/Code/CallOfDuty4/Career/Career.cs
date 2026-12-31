namespace IWEngine.CallOfDuty4;

/// <summary>How far this player has come in the game, kept on their own computer.</summary>
static class Career
{
	const string File = "cod4_career.txt";
	const float SaveWait = 4;
	public const int OwnClasses = 5;

	static bool _read, _changed;
	static RealTimeSince _sinceSave = 0;
	static int _points;
	static readonly Dictionary<string, int> _kills = new( StringComparer.OrdinalIgnoreCase ), _heads = new( StringComparer.OrdinalIgnoreCase ), _deeds = new( StringComparer.OrdinalIgnoreCase );
	static readonly string[] _classes = new string[OwnClasses], _names = new string[OwnClasses];

	public static int Points { get { Read(); return _points; } }
	public static Rank Rank => Ranks.Of( Points );
	public static int Level => Rank?.Number ?? 1;

	static void Read()
	{
		if ( _read ) return;
		_read = true;
		if ( !FileSystem.Data.FileExists( File ) ) return;
		foreach ( var line in FileSystem.Data.ReadAllText( File ).Split( '\n' ).Select( x => x.Trim().Split( ' ' ) ).Where( x => x.Length > 1 ) )
			switch ( line[0] )
			{
				case "points": _points = Math.Max( 0, line[1].ToInt() ); break;
				case "kills" when line.Length > 2: _kills[line[1]] = line[2].ToInt(); break;
				case "heads" when line.Length > 2: _heads[line[1]] = line[2].ToInt(); break;
				case "deed" when line.Length > 2: _deeds[line[1]] = line[2].ToInt(); break;
				case "name" when line.Length > 2 && line[1].ToInt( -1 ) is >= 0 and < OwnClasses and var which: _names[which] = string.Join( ' ', line.Skip( 2 ) ); break;
				case "class" when line.Length > 2 && line[1].ToInt( -1 ) is >= 0 and < OwnClasses and var number: _classes[number] = line[2]; break;
			}
	}

	/// <summary>Write it down, but not after every single shot.</summary>
	public static void Save( bool now = false )
	{
		if ( !_changed || !now && _sinceSave < SaveWait ) return;
		(_changed, _sinceSave) = (false, 0);
		FileSystem.Data.WriteAllText( File, string.Join( '\n', new[] { $"points {_points}" }.Concat( _kills.Select( x => $"kills {x.Key} {x.Value}" ) ).Concat( _heads.Select( x => $"heads {x.Key} {x.Value}" ) ).Concat( _deeds.Select( x => $"deed {x.Key} {x.Value}" ) )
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

	public static int Done( Challenge what )
	{
		Read();
		return what.Gun is { } gun ? Done( gun, what.Heads ) : _deeds.GetValueOrDefault( what.Key );
	}

	/// <summary>Did something that there's a challenge for.</summary>
	/// <returns>The steps of it that are done with that.</returns>
	public static Challenge[] Did( string key, int count = 1 )
	{
		Read();
		var steps = Ranks.Challenges.Where( x => x.Gun is null && x.Key == key ).ToArray();
		if ( steps.Length == 0 || !IsOpen( steps[0] ) ) return [];
		int before = _deeds.GetValueOrDefault( key ), most = steps[^1].Need;
		if ( before >= most ) return [];
		int now = _deeds[key] = Math.Min( most, before + count );
		_changed = true;
		return steps.Where( x => x.Need > before && x.Need <= now ).ToArray();
	}

	public static bool IsOpen( Challenge what ) => Match.EverythingOpen || Level >= Ranks.LevelFor( what );
	static int Done( string gun, bool heads )
	{
		Read();
		return (heads ? _heads : _kills).GetValueOrDefault( gun );
	}

	/// <summary>Killed someone with a gun.</summary>
	/// <returns>The challenges that are done with that.</returns>
	public static Challenge[] Count( string gun, bool head )
	{
		Read();
		if ( !IsOpen( Ranks.ChallengeFeature ) ) return [];
		_changed = true;
		_kills[gun] = _kills.GetValueOrDefault( gun ) + 1;
		if ( head ) _heads[gun] = _heads.GetValueOrDefault( gun ) + 1;
		return Ranks.Challenges.Where( x => string.Equals( x.Gun, gun, StringComparison.OrdinalIgnoreCase ) && Done( x ) == x.Need && (head || !x.Heads) ).ToArray();
	}

	/// <summary>Whether a gun, perk or feature can be had by now.</summary>
	public static bool IsOpen( string what ) => Match.EverythingOpen || Level >= Ranks.LevelFor( what );

	/// <summary>Whether an attachment or a colour can be had for a gun by now.</summary>
	public static bool IsOpen( string gun, string extra ) => extra == Kit.None || (extra == Camo.Golden ? Match.EverythingOpen || IsDoneWith( gun ) : IsOpenFor( gun, extra ));

	/// <summary>Gold is for those who did all there is to do with every gun of its kind.</summary>
	static bool IsDoneWith( string gun )
	{
		int kind = ClassOfGun( gun );
		return IsOpen( Ranks.ChallengeFeature ) && Ranks.Challenges.Where( x => x.Gun is not null && ClassOfGun( x.Gun ) == kind ).All( x => Done( x ) >= x.Need );
	}

	static int ClassOfGun( string gun ) => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.GetGun( $"{gun}_mp" )?.Weapon.Class ?? -1;

	static bool IsOpenFor( string gun, string extra ) => Match.EverythingOpen || Level >= Ranks.LevelFor( $"{gun} {extra}" ) && (Ranks.ChallengeFor( gun, extra ) is not { } first || Done( first ) >= first.Need);

	/// <summary>What still has to be done for something that isn't open.</summary>
	public static string Missing( string what ) => $"Opens at level {Ranks.LevelFor( what )}.";
	public static string Missing( string gun, string extra ) => Ranks.ChallengeFor( gun, extra ) is { } first && Done( first ) < first.Need ? $"{first.Title}: {(first.Heads ? "headshots" : "kills")} with this gun, {Done( first )} of {first.Need}." : Missing( $"{gun} {extra}" );

	/// <summary>One of the player's own classes.</summary>
	public static Kit ClassOf( int number )
	{
		Read();
		return _classes.ElementAtOrDefault( number ) is { } text ? Kit.Read( text ) : Kit.Standard( number );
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

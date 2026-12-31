namespace IWEngine.CallOfDuty;

// What the rules of each kind of match work with, on the host unless it says otherwise
public sealed partial class Match
{
	const float NoteTime = 6, HoldPause = 0.3f, RoundPause = 5;

	ModeRules _rules;
	[Sync( SyncFlags.FromHost )] int SentMode { get; set; }
	/// <summary>How it's played right now. On every computer.</summary>
	internal ModeRules Rules
	{
		get
		{
			if ( _rules is null || _rulesOf != SentMode ) (_rules, _rulesOf) = (ModeRules.For( (MatchMode)SentMode ), SentMode);
			_rules.Match = this;
			return _rules;
		}
	}
	int _rulesOf = -1;

	/// <summary>Which round it is, in those kinds of matches that have them.</summary>
	[Sync( SyncFlags.FromHost )] internal int Round { get; private set; }
	internal TimeSince SinceRound { get; private set; } = 0;
	/// <summary>What was blown up so far, which the map shows.</summary>
	[Sync( SyncFlags.FromHost )] string BlownUp { get; set; } = "";
	/// <summary>The seconds that everyone has to wait who's dead, or below zero for not before the next round.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Waits { get; set; } = new();
	readonly Dictionary<Guid, TimeUntil> _returns = [];
	bool _roundOver;
	TimeUntil _nextRound;

	internal bool IsPlaying => Phase == MatchPhase.Play && !_roundOver;
	/// <summary>Who defused last, as they may have let go of the key by the time that somebody asks.</summary>
	internal Guid LastWorker { get; set; }

	/// <summary>Someone who's alive.</summary>
	/// <param name="Drives">They sit in something, so they can't carry or capture anything.</param>
	internal readonly record struct Person( Guid Id, GameObject Body, Vector3 At, Team Team, bool Drives, EnemySoldier Soldier );

	internal IEnumerable<Person> People()
	{
		foreach ( var player in Alive( Scene ) )
			if ( IdOf( player ) is var id && Teams.ContainsKey( id ) ) yield return new( id, player.GameObject, player.WorldPosition, TeamOf( id ), Vehicle.SeatOf( player ).IsValid(), null );
		foreach ( var (id, bot) in _bots )
			if ( bot.Soldier.IsValid() && !bot.Soldier.IsGone ) yield return new( id, bot.Soldier.GameObject, bot.Soldier.WorldPosition, TeamOf( id ), bot.Soldier.IsSeated, bot.Soldier );
	}

	internal IEnumerable<Guid> Members( Team team ) => Teams.Where( x => x.Value == (int)team ).Select( x => x.Key );
	internal int CountOf( Team team ) => Teams.Count( x => x.Value == (int)team );

	/// <summary>Where someone is, or null when they're dead. On every computer.</summary>
	internal GameObject BodyOf( Guid id )
	{
		if ( id == Guid.Empty ) return null;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) if ( IdOf( player ) == id && Sandbox.Npcs.BaseNpc.IsLiveTarget( player.GameObject ) ) return player.GameObject;
		foreach ( var soldier in Scene.GetAllComponents<EnemySoldier>() ) if ( soldier.Fighter == id && !soldier.IsGone ) return soldier.GameObject;
		return null;
	}

	internal static float FacingOf( GameObject body ) => body.GetComponent<PlayerController>() is { } player ? player.EyeAngles.yaw : body.GetComponent<EnemySoldier>()?.Facing ?? body.WorldRotation.Yaw();

	// The use key

	readonly Dictionary<Guid, TimeSince> _holds = [];
	RealTimeUntil _nextHold = 0;
	bool _held;

	/// <summary>Let the host know whether this player holds the key.</summary>
	void TellHold()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || Phase != MatchPhase.Play ) return;
		bool holds = !IsMenuOpen && !IsInLobby && (Input.Down( "use" ) || HasKeys && Input.Down( UseKey ));
		if ( holds == _held && !(holds && _nextHold) ) return;
		(_held, _nextHold) = (holds, HoldPause);
		Hold( holds );
	}

	[Rpc.Host]
	static void Hold( bool holds )
	{
		if ( Current is not { } match ) return;
		var id = Rpc.Caller?.Id ?? MyId;
		if ( holds ) match._holds[id] = 0;
		else match._holds.Remove( id );
	}

	/// <summary>Soldiers do what there is to do whenever nobody shoots at them.</summary>
	internal bool IsHolding( Person who ) => who.Soldier is { } soldier ? soldier.IsCalm : _holds.TryGetValue( who.Id, out var since ) && since < HoldPause * 3;

	/// <summary>Whether a soldier has something more important to do right there than to look for a car.</summary>
	internal bool HasWork( EnemySoldier soldier ) => Scene.GetAllComponents<Goal>().Any( x => x.Worker == soldier.Fighter || x.Owner != TeamOf( soldier.Fighter ) && x.WorldPosition.Distance( soldier.WorldPosition ) < 450 );

	// Points

	internal void Award( Guid id, int points )
	{
		if ( id == Guid.Empty || !Teams.ContainsKey( id ) ) return;
		Scores[id] = Scores.GetValueOrDefault( id ) + points;
		if ( !Rules.ScoresTeams && Scores[id] >= Limit ) Finish();
	}

	internal void AwardTeam( Team team, int points )
	{
		if ( Phase != MatchPhase.Play ) return;
		if ( team == Team.Allies ) AlliesScore = Math.Min( Limit, AlliesScore + points );
		else AxisScore = Math.Min( Limit, AxisScore + points );
		if ( Math.Max( AlliesScore, AxisScore ) >= Limit && Rules.RoundMinutes <= 0 ) Finish();
	}

	// Rounds

	internal void SetClock( float seconds ) => (HasEnd, Ends) = (true, seconds);

	void StartRound()
	{
		(_roundOver, SinceRound, BlownUp) = (false, 0, "");
		Round++;
		if ( Rules.RoundMinutes > 0 ) SetClock( Rules.RoundMinutes * 60 );
		Rules.Clear();
		ClearVehicles();
		Rules.Start();
		if ( Round > 1 ) StartOver();
	}

	internal void EndRound( Team winner, string why, string sound = null )
	{
		if ( !IsPlaying ) return;
		(_roundOver, _nextRound, HasEnd) = (true, RoundPause, false);
		Tell( Team.None, why, sound );
		AwardTeam( winner, 1 );
		_ = AnnounceLater( winner == Team.Axis ? "MP_announcer_axis_win" : "MP_announcer_allies_win", sound is null ? 0.5f : 2.5f );
	}

	async Task AnnounceLater( string sound, float wait )
	{
		await Task.Delay( (int)(wait * 1000) );
		if ( Phase == MatchPhase.Play ) Announce( sound );
	}

	/// <summary>Everyone goes back to where their side starts, with everything that they had at first.</summary>
	internal void StartOver()
	{
		foreach ( var seat in Scene.GetAllComponents<VehicleSeat>().Where( x => x.IsOccupied ).ToArray() )
			if ( seat.GetOccupant() is { } player ) Unseat( player, seat );
		foreach ( var entry in _entries.Values ) entry.Body = null;
		foreach ( var bot in _bots.Values )
		{
			if ( bot.Soldier.IsValid() ) bot.Soldier.GameObject.Destroy();
			(bot.Soldier, bot.Back) = (null, 0);
		}
		foreach ( var grenade in Scene.GetAllComponents<Grenade>().ToArray() ) grenade.GameObject.Destroy();
		foreach ( var loot in Scene.GetAllComponents<Loot>().ToArray() ) loot.GameObject.Destroy();
		_used.Clear();
		BringBack();
	}

	/// <summary>All of the dead are in again.</summary>
	internal void BringBack()
	{
		foreach ( var id in _returns.Keys.ToArray() ) Return( id );
		foreach ( var bot in _bots.Values ) if ( !bot.Soldier.IsValid() ) bot.Back = 0;
	}

	/// <summary>Their own computer does the rest, see <see cref="KeepOut"/>.</summary>
	void Return( Guid id )
	{
		_returns.Remove( id );
		Waits.Remove( id );
	}

	/// <summary>Someone died and may have to wait.</summary>
	void HoldBack( Guid id )
	{
		if ( Rules.BackIn( id ) is not { } wait ) return;
		if ( _bots.TryGetValue( id, out var bot ) )
		{
			bot.Back = wait < 0 ? 100000 : wait;
			return;
		}
		_returns[id] = wait < 0 ? 100000 : wait;
		Waits[id] = wait < 0 ? -1 : (int)MathF.Ceiling( wait );
	}

	void TendReturns()
	{
		foreach ( var (id, time) in _returns.ToArray() )
		{
			if ( time ) Return( id );
			else if ( Waits.GetValueOrDefault( id ) is var shown && shown >= 0 && (int)MathF.Ceiling( time ) is var left && left != shown ) Waits[id] = left;
		}
	}

	void TendRules()
	{
		TendReturns();
		if ( _roundOver )
		{
			if ( !_nextRound ) return;
			if ( Math.Max( AlliesScore, AxisScore ) >= Limit ) Finish();
			else StartRound();
			return;
		}
		Rules.Tick();
	}

	/// <summary>Put someone on the other side, without anyone having killed them.</summary>
	internal void ChangeSide( Guid id, Team team )
	{
		Enlist( id, team );
		if ( _entries.TryGetValue( id, out var entry ) && entry.Body.IsValid() && BodyOf( id ).IsValid() )
		{
			if ( entry.Body.GetComponent<PlayerController>() is { } player && Vehicle.SeatOf( player ) is { } seat ) Unseat( player, seat );
			entry.Body = null;
		}
		if ( !_bots.TryGetValue( id, out var bot ) || !bot.Soldier.IsValid() ) return;
		bot.Soldier.GameObject.Destroy();
		(bot.Soldier, bot.Back) = (null, 1);
	}

	// What everyone gets to know

	readonly List<(string Text, RealTimeSince Since)> _notes = [];

	/// <summary>The game's own words with a name in them, without its marks for colours.</summary>
	internal static string Text( string key, string name = null )
	{
		var text = Words( key );
		if ( name is not null ) text = text.Contains( "&&1" ) ? text.Replace( "&&1", name ) : text.Contains( "%s" ) ? text.Replace( "%s", name ) : $"{text} {name}";
		var clean = new System.Text.StringBuilder();
		for ( int i = 0; i < text.Length; i++ )
		{
			if ( text[i] == '^' && i + 1 < text.Length && char.IsDigit( text[i + 1] ) ) i++;
			else if ( text[i] == '\\' && i + 1 < text.Length && text[i + 1] == 'n' ) (_, i) = (clean.Append( ' ' ), i + 1);
			else clean.Append( text[i] is '\n' or '\r' ? ' ' : text[i] );
		}
		return clean.ToString();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ForgetNotes() => Current?._notes.Clear();

	/// <param name="team">Who reads it, or none for everyone.</param>
	/// <param name="sound">What they hear along with it. After a ~, it's said in their own language.</param>
	/// <param name="hears">Who hears it, when that isn't everyone who reads it.</param>
	internal void Tell( Team team, string text, string sound = null, Team hears = Team.None ) => ShowNote( Guid.Empty, (int)team, text, sound, (int)hears );
	internal void TellOne( Guid id, string text ) => ShowNote( id, 0, text, null, 0 );
	/// <summary>Let the radio of a side say something.</summary>
	internal void Speak( Team team, string what ) => ShowNote( Guid.Empty, (int)team, null, $"~{what}", 0 );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowNote( Guid one, int team, string text, string sound, int hears )
	{
		if ( Current is not { } match || Application.IsDedicatedServer || one != Guid.Empty && one != MyId || team != 0 && (int)match.TeamOf( MyId ) != team ) return;
		if ( !string.IsNullOrEmpty( text ) )
		{
			match._notes.Add( (text, 0) );
			if ( match._notes.Count > 4 ) match._notes.RemoveAt( 0 );
		}
		if ( sound is null || hears != 0 && (int)match.TeamOf( MyId ) != hears ) return;
		if ( sound[0] == '~' ) sound = $"{match.NationOf( MyId ) switch { "british" => "uk", "russian" => "ru", "german" => "ge", _ => "us" }}_{sound[1..]}";
		Mount?.Sounds?.PlayFlat( sound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlayAt( string sound, Vector3 at ) => Mount?.Sounds?.PlayAt( sound, at );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlayEffect( string effect, Vector3 at )
	{
		if ( !Application.IsDedicatedServer && Current is { } match ) Effects.Play( match.Scene, effect, at );
	}

	/// <summary>Something that the map has a second look for is gone.</summary>
	internal void Explode( string what )
	{
		if ( !string.IsNullOrEmpty( what ) ) BlownUp += $"|{what}|";
	}

	// On every computer

	string _arranged;
	MapFiller _arrangedMap;

	/// <summary>Show what the map has for this kind of match.</summary>
	void Arrange()
	{
		if ( Map is not { } map ) return;
		var wanted = Phase == MatchPhase.Off ? "" : $"{SentMode}{BlownUp}";
		if ( wanted == _arranged && _arrangedMap == map ) return;
		(_arranged, _arrangedMap) = (wanted, map);
		map.Arrange( Phase == MatchPhase.Off ? MapFiller.UsualKinds : Rules.Kinds, Phase == MatchPhase.Off ? "" : BlownUp );
	}

	Component _waiter;
	RealTimeSince _sinceDead = 0;
	int _watched;

	/// <summary>Sandbox would bring this player back before it's time.</summary>
	void KeepOut()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		bool waits = Phase == MatchPhase.Play && Waits.ContainsKey( MyId ) && !(Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ));
		if ( !waits )
		{
			_sinceDead = 0;
			// Not while they still watch how they died
			if ( _waiter.IsValid() && Replay.Current is { IsBusy: true } ) return;
			if ( _waiter.IsValid() )
			{
				_waiter.Enabled = true;
				if ( Phase == MatchPhase.Play ) Replay.Respawn( _waiter );
			}
			_waiter = null;
			return;
		}
		if ( _sinceDead < 1.5f ) return;
		foreach ( var observer in Scene.GetAllComponents<Component>().Where( x => x.GetType().Name == "PlayerObserver" && !x.IsProxy ).ToArray() )
		{
			observer.Enabled = false;
			_waiter = observer;
		}
		if ( Input.Pressed( "attack1" ) ) _watched++;
	}

	/// <summary>Those who wait look over the shoulder of a friend.</summary>
	void WatchFriend()
	{
		if ( !_waiter.IsValid() || _sinceDead < 3 || Replay.Current is { IsBusy: true } || !Scene.Camera.IsValid() ) return;
		var friends = Seen().Where( x => x.Id != MyId && (!IsTeams || TeamOf( x.Id ) == TeamOf( MyId )) ).OrderBy( x => x.Id ).ToArray();
		if ( friends.Length == 0 || BodyOf( friends[_watched % friends.Length].Id ) is not { } body ) return;
		var way = Rotation.From( 12, FacingOf( body ), 0 );
		var from = body.WorldPosition + Vector3.Up * 64;
		var hit = Scene.Trace.Ray( from, from - way.Forward * 110 + way.Right * 18 ).Radius( 6 ).IgnoreGameObjectHierarchy( body.Root ).WithoutTags( "trigger", "playercontroller", MapFiller.ClipTag, "player", "npc" ).Run();
		(Scene.Camera.WorldPosition, Scene.Camera.WorldRotation) = (hit.EndPosition, way);
	}
}

namespace IWEngine.CallOfDuty;

public enum MatchPhase { Off, Play, Over }
public enum MatchMode
{
	[Title( "Team Deathmatch" )] TeamDeathmatch, Deathmatch, [Title( "Search and Destroy" )] SearchAndDestroy, Retrieval, Headquarters, [Title( "Behind Enemy Lines" )] BehindEnemyLines,
	[Title( "Capture the Flag" )] CaptureTheFlag, Domination, [Title( "Base Assault" )] BaseAssault
}
public enum SkillLevel { Easy, Normal, Hard }

/// <summary>A match like in the game's multiplayer. The host runs it, everyone else gets told.</summary>
[Hide]
public sealed partial class Match : GameObjectSystem<Match>, Component.IDamageable.IEvents
{
	// Not saved, so that nobody's next game starts with a war
	[Title( "Match" ), Group( "Call of Duty" ), Order( -12 )]
	[ConVar( "cod.match", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Start a match with the rules of Call of Duty. Turn it off to stop. Best on one of its maps, which the lobby takes everyone to." )]
	public static bool Enabled { get; set; }

	[Title( "Game Type" ), Group( "Call of Duty" ), Order( -11 )]
	[ConVar( "cod.gametype", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "What a match is about. The last three only work on maps of United Offensive, and some others need a map that has places for them. Anywhere else, it's Team Deathmatch." )]
	public static MatchMode Mode { get; set; }

	[Title( "Time Limit" ), Group( "Call of Duty" ), Order( -10 ), Range( 0, 60 ), Step( 1 )]
	[ConVar( "cod.time_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Minutes that a match takes, or 0 to go on until someone has the score." )]
	public static int TimeLimit { get; set; } = 30;

	[Title( "Score Limit" ), Group( "Call of Duty" ), Order( -9 ), Range( 0, 200 ), Step( 5 )]
	[ConVar( "cod.score_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The score that wins, or 0 for the original's, which every kind of match has its own of." )]
	public static int ScoreLimit { get; set; }

	[Title( "Bots" ), Group( "Call of Duty" ), Order( -8 ), Range( 0, 16 ), Step( 1 )]
	[ConVar( "cod.bots", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How many soldiers join a match who fight by themselves." )]
	public static int BotCount { get; set; } = 7;

	[Title( "Bot Skill" ), Group( "Call of Duty" ), Order( -7 )]
	[ConVar( "cod.bot_skill", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How fast and how well soldiers aim who fight by themselves." )]
	public static SkillLevel BotSkill { get; set; } = SkillLevel.Normal;

	[Title( "Friendly Fire" ), Group( "Call of Duty" ), Order( -6 )]
	[ConVar( "cod.friendly_fire", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "When there are teams, let people hurt their own team." )]
	public static bool FriendlyFire { get; set; }

	[Title( "Match Weapons" ), Group( "Call of Duty" ), Order( -4 )]
	[ConVar( "cod.classic_weapons", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, have only a gun, a pistol and grenades, with the keys of the original: C crouches, Ctrl lies down, Shift or V strikes, G gets out a grenade, 5 to 7 are what United Offensive adds, where Shift sprints, M changes how a gun fires and F picks up." )]
	public static bool ClassicRules { get; set; } = true;

	[Title( "Match HUD" ), Group( "Call of Duty" ), Order( -3 )]
	[ConVar( "cod.hud", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show the screen of the original game instead of Sandbox's." )]
	public static bool ClassicHud { get; set; } = true;

	const float OverTime = 10;

	public MatchPhase Phase { get => (MatchPhase)SentPhase; private set => SentPhase = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentPhase { get; set; }
	/// <summary>How it's played right now, as the setting may be for the next one already.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsTeams { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }
	[Sync( SyncFlags.FromHost )] bool HasEnd { get; set; }
	[Sync( SyncFlags.FromHost )] int AlliesScore { get; set; }
	[Sync( SyncFlags.FromHost )] int AxisScore { get; set; }
	/// <summary>Who won: a team, someone, or nobody when it's a tie.</summary>
	[Sync( SyncFlags.FromHost )] int WinnerTeam { get; set; }
	[Sync( SyncFlags.FromHost )] Guid Winner { get; set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>Whether there is a match going on.</summary>
	internal static bool IsRunning => Current is { Phase: not MatchPhase.Off };
	/// <summary>Nobody can do anything anymore once it's over.</summary>
	internal static bool IsFrozen => Current is { Phase: MatchPhase.Over };
	/// <summary>Whether players are held to what the original lets them carry, with its keys.</summary>
	internal static bool HasKeys => ClassicRules && IsRunning;
	internal PlayerController Me => Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
	internal int Limit => ScoreLimit > 0 ? ScoreLimit : Rules.Limit;

	MapFiller _map;
	/// <summary>The map that everyone is on, once it's all there.</summary>
	internal MapFiller Map => _map.IsValid() && _map.IsFilled ? _map : _map = MapFiller.Of( Scene );
	bool IsMapReady => Scene.GetAllComponents<MapFiller>().All( x => x.IsFilled );

	TimeUntil _next;
	/// <summary>No other match comes after this one.</summary>
	bool _ends;

	public Match( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, -1003, ReadLobby, "Call of Duty lobby" );
		Listen( Stage.StartUpdate, -1002, ReadMenu, "Call of Duty menu" );
		Listen( Stage.StartUpdate, -1001, TellWishes, "Call of Duty players" );
		Listen( Stage.FinishUpdate, 1000, ReleaseKeys, "Call of Duty lobby" );
		Listen( Stage.StartFixedUpdate, -1001, HoldKeys, "Call of Duty lobby" );
		Listen( Stage.FinishFixedUpdate, 1000, ReleaseKeys, "Call of Duty lobby" );
		Listen( Stage.StartUpdate, -1002, KeepOut, "Call of Duty players" );
		Listen( Stage.StartUpdate, -1001, TellHold, "Call of Duty keys" );
		Listen( Stage.StartUpdate, -10, Arrange, "Call of Duty map" );
		Listen( Stage.FinishUpdate, 4, WatchFriend, "Call of Duty players" );
		Listen( Stage.StartUpdate, -1000, ReadKeys, "Call of Duty keys" );
		Listen( Stage.StartFixedUpdate, -1000, Silence, "Call of Duty keys" );
		Listen( Stage.StartFixedUpdate, 0, Run, "Call of Duty match" );
		Listen( Stage.FinishUpdate, -10, Greet, "Call of Duty match" );
		Listen( Stage.PrepareRender, 0, Draw, "Call of Duty display" );
		Listen( Stage.PrepareRender, 3, DrawLoading, "Call of Duty loading" );
		Listen( Stage.PrepareRender, 4, DrawLobby, "Call of Duty lobby" );
	}

	/// <summary>Players who can be shot.</summary>
	static IEnumerable<PlayerController> Alive( Scene scene ) => scene.GetAllComponents<PlayerController>().Where( x => Sandbox.Npcs.BaseNpc.IsLiveTarget( x.GameObject ) );

	void Run()
	{
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		if ( !Enabled || Mount is not { IsMounted: true } )
		{
			if ( Phase != MatchPhase.Off ) Stop();
			Restore();
			TendVehicles();
			return;
		}
		switch ( Phase )
		{
			case MatchPhase.Off when Alive( Scene ).Any() && IsMapReady && IsEveryoneHere:
				Begin();
				break;
			case MatchPhase.Play:
				TendFighters();
				TendRules();
				TendVehicles();
				if ( Phase != MatchPhase.Play || !HasEnd || Ends > 0 ) break;
				if ( Rules.RoundMinutes > 0 ) Rules.TimeUp();
				else Finish();
				break;
			case MatchPhase.Over when _next && _ends:
				Enabled = false;
				break;
			case MatchPhase.Over when _next:
				Begin();
				break;
		}
	}

	void Begin()
	{
		var mode = Map is { } map && MapKind.Find( map.Map ) is { } kind && ModeRules.For( Mode ).Fits( kind ) || Mode is MatchMode.Deathmatch or MatchMode.TeamDeathmatch ? Mode : MatchMode.TeamDeathmatch;
		_rules?.Clear();
		(SentMode, _rules, Round) = ((int)mode, null, 0);
		IsTeams = Rules.IsTeams;
		ForgetFighters();
		ForgetNotes();
		ForgetScores();
		_ends = false;
		HasEnd = TimeLimit > 0;
		Ends = TimeLimit * 60;
		_fromLobby = false;
		// The places that everyone starts at are looked for as soon as they're in
		Phase = MatchPhase.Play;
		StartRound();
		TendFighters();
	}

	void ForgetScores()
	{
		(AlliesScore, AxisScore, WinnerTeam, Winner) = (0, 0, 0, Guid.Empty);
		Scores.Clear();
		Deaths.Clear();
		_bodies.Clear();
		_returns.Clear();
		Waits.Clear();
		(_roundOver, BlownUp) = (false, "");
	}

	/// <summary>Someone has won, or the time is up.</summary>
	internal void Finish()
	{
		if ( Phase != MatchPhase.Play ) return;
		Phase = MatchPhase.Over;
		_next = OverTime;
		// Everyone may see the end of it
		Waits.Clear();
		if ( Rules.ScoresTeams )
		{
			WinnerTeam = (int)(AlliesScore == AxisScore ? Team.None : AlliesScore > AxisScore ? Team.Allies : Team.Axis);
			Announce( (Team)WinnerTeam switch { Team.Allies => "MP_announcer_allies_win", Team.Axis => "MP_announcer_axis_win", _ => "MP_announcer_round_draw" } );
			return;
		}
		var best = Everyone().OrderByDescending( x => x.Score ).Take( 2 ).ToArray();
		bool tie = best.Length == 0 || best.Length > 1 && best[0].Score == best[1].Score;
		Winner = tie ? Guid.Empty : best[0].Id;
		if ( tie ) Announce( "MP_announcer_round_draw" );
		else Announce( TeamOf( Winner ) == Team.Axis ? "MP_announcer_axis_win" : "MP_announcer_allies_win" );
	}

	void Stop()
	{
		_rules?.Clear();
		ClearVehicles();
		Phase = MatchPhase.Off;
		ForgetFighters();
		ForgetScores();
	}

	/// <summary>Let everyone hear something, wherever they are.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Announce( string sound ) => Mount?.Sounds?.PlayFlat( sound );
}

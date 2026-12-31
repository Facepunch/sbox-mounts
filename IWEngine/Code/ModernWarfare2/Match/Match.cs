namespace IWEngine.ModernWarfare2;

public enum MatchPhase { Off, Play, Over }
public enum MatchMode
{
	[Title( "Team Deathmatch" )] TeamDeathmatch, [Title( "Free-for-all" )] FreeForAll, [Title( "Domination" )] Domination, [Title( "Search and Destroy" )] SearchAndDestroy,
	[Title( "Demolition" )] Demolition, [Title( "Sabotage" )] Sabotage, [Title( "Capture the Flag" )] CaptureTheFlag, [Title( "Headquarters" )] Headquarters
}
public enum SkillLevel { Easy, Normal, Hard }

/// <summary>A match like in the game's multiplayer. The host runs it, everyone else gets told.</summary>
[Hide]
public sealed partial class Match : GameObjectSystem<Match>, Component.IDamageable.IEvents
{
	// Not saved, so that nobody's next game starts with a war
	[Title( "Match" ), Group( "Modern Warfare 2" ), Order( -12 )]
	[ConVar( "mw2.match", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Start a match with the rules of Modern Warfare 2. Turn it off to stop. Best on one of its maps, which the lobby takes everyone to." )]
	public static bool Enabled { get; set; }

	[Title( "Game Type" ), Group( "Modern Warfare 2" ), Order( -11 )]
	[ConVar( "mw2.gametype", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Team Deathmatch two sides fight each other, in Free-for-all everyone is on their own. The others are about places or things." )]
	public static MatchMode Mode { get; set; }

	[Title( "Time Limit" ), Group( "Modern Warfare 2" ), Order( -10 ), Range( 0, 60 ), Step( 1 )]
	[ConVar( "mw2.time_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Minutes that a match takes, or 0 to go on until someone has the score." )]
	public static int TimeLimit { get; set; } = 10;

	[Title( "Score Limit" ), Group( "Modern Warfare 2" ), Order( -9 ), Range( 0, 10000 ), Step( 50 )]
	[ConVar( "mw2.score_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The score that wins, or 0 for the original's: 7500 for a team with 100 for each kill, and 1000 for someone alone with 50 for each." )]
	public static int ScoreLimit { get; set; }

	[Title( "Bots" ), Group( "Modern Warfare 2" ), Order( -8 ), Range( 0, 16 ), Step( 1 )]
	[ConVar( "mw2.bots", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How many soldiers join a match who fight by themselves." )]
	public static int BotCount { get; set; } = 7;

	[Title( "Bot Skill" ), Group( "Modern Warfare 2" ), Order( -7 )]
	[ConVar( "mw2.bot_skill", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How fast and how well soldiers aim who fight by themselves." )]
	public static SkillLevel BotSkill { get; set; } = SkillLevel.Normal;

	[Title( "Friendly Fire" ), Group( "Modern Warfare 2" ), Order( -6 )]
	[ConVar( "mw2.friendly_fire", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Team Deathmatch, let people hurt their own team." )]
	public static bool FriendlyFire { get; set; }

	[Title( "Match Weapons" ), Group( "Modern Warfare 2" ), Order( -4 )]
	[ConVar( "mw2.classic_weapons", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, have only a gun, a pistol and grenades, with the keys of the original: C crouches, Ctrl lies down, Shift sprints, V uses the knife, G throws a grenade, T throws the other one and F picks up." )]
	public static bool ClassicRules { get; set; } = true;

	[Title( "Match HUD" ), Group( "Modern Warfare 2" ), Order( -3 )]
	[ConVar( "mw2.hud", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show the screen of the original game instead of Sandbox's." )]
	public static bool ClassicHud { get; set; } = true;

	[Title( "Hardcore" ), Group( "Modern Warfare 2" ), Order( -6 )]
	[ConVar( "mw2.hardcore", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Everyone has 30 health that doesn't come back, friendly fire hurts, and there's hardly anything on the screen." )]
	public static bool Hardcore { get; set; }

	const float OverTime = 10;

	public MatchPhase Phase { get => (MatchPhase)SentPhase; private set => SentPhase = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentPhase { get; set; }
	/// <summary>How it's played right now, as the setting may be for the next one already.</summary>
	[Sync( SyncFlags.FromHost )] int SentMode { get; set; }
	internal MatchMode Played => (MatchMode)SentMode;
	public bool IsTeams => Played != MatchMode.FreeForAll;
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
	internal static bool IsFrozen => Current is { Phase: MatchPhase.Over } or { Phase: MatchPhase.Play, IsBetween: true };
	/// <summary>Whether players are held to what the original lets them carry, with its keys.</summary>
	internal static bool HasKeys => ClassicRules && IsRunning;
	internal PlayerController Me => Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
	int Limit => LimitIn( Played );
	/// <summary>A limit that was set for another way to play means nothing in this one.</summary>
	static int LimitIn( MatchMode mode ) => ScoreLimit > 0 && ScoreLimit <= LimitsOf( mode ).Max() && ScoreLimit >= LimitsOf( mode ).Where( x => x > 0 ).Min() ? ScoreLimit : UsualLimit( mode );

	MapFiller _map;
	/// <summary>The map that everyone is on, once it's all there.</summary>
	MapFiller Map => _map.IsValid() && _map.IsFilled ? _map : _map = MapFiller.Of( Scene );
	bool IsMapReady => Scene.GetAllComponents<MapFiller>().All( x => x.IsFilled );

	TimeUntil _next;
	TimeSince _sinceBegin = 100;
	/// <summary>No other match comes after this one.</summary>
	bool _ends;

	public Match( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, -1005, ReadRemote, "Modern Warfare 2 support" );
		Listen( Stage.FinishUpdate, 100, PlaceRemote, "Modern Warfare 2 support" );
		Listen( Stage.StartUpdate, 3, HearNuke, "Modern Warfare 2 support" );
		Listen( Stage.StartUpdate, -1004, ReadGuns, "Modern Warfare 2 gun menu" );
		Listen( Stage.StartUpdate, -1003, ReadLobby, "Modern Warfare 2 lobby" );
		Listen( Stage.StartUpdate, -1002, ReadMenu, "Modern Warfare 2 menu" );
		Listen( Stage.StartUpdate, -1001, TellWishes, "Modern Warfare 2 players" );
		Listen( Stage.FinishUpdate, 1000, ReleaseKeys, "Modern Warfare 2 lobby" );
		Listen( Stage.StartFixedUpdate, -1001, HoldKeys, "Modern Warfare 2 lobby" );
		Listen( Stage.FinishFixedUpdate, 1000, ReleaseKeys, "Modern Warfare 2 lobby" );
		Listen( Stage.StartUpdate, -999, HoldDead, "Modern Warfare 2 match" );
		Listen( Stage.StartUpdate, -1000, ReadKeys, "Modern Warfare 2 keys" );
		Listen( Stage.StartFixedUpdate, -1000, Silence, "Modern Warfare 2 keys" );
		Listen( Stage.StartUpdate, 0, Breathe, "Modern Warfare 2 breath" );
		Listen( Stage.StartUpdate, 1, HearStart, "Modern Warfare 2 announcer" );
		Listen( Stage.StartUpdate, 2, TendCareer, "Modern Warfare 2 career" );
		Listen( Stage.StartFixedUpdate, 0, Run, "Modern Warfare 2 match" );
		Listen( Stage.FinishUpdate, -10, Greet, "Modern Warfare 2 match" );
		Listen( Stage.PrepareRender, 0, Draw, "Modern Warfare 2 display" );
		Listen( Stage.PrepareRender, 2, DrawGuns, "Modern Warfare 2 gun menu" );
		Listen( Stage.PrepareRender, 3, DrawLoading, "Modern Warfare 2 loading" );
		Listen( Stage.PrepareRender, 4, DrawLobby, "Modern Warfare 2 lobby" );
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
			return;
		}
		switch ( Phase )
		{
			case MatchPhase.Off when Alive( Scene ).Any() && IsMapReady && IsEveryoneHere:
				Begin();
				break;
			case MatchPhase.Play:
				TendFighters();
				TendStreaks();
				TendDeeds();
				TendGoals();
				TendNews();
				if ( Phase == MatchPhase.Play && HasEnd && Ends <= 0 ) RunOut();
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
		SentMode = (int)PlayedMode;
		ForgetFighters();
		ForgetScores();
		_ends = false;
		_sinceBegin = 0;
		ForgetRounds();
		HasEnd = MinutesOf( Played ) > 0;
		Ends = MinutesOf( Played ) * 60;
		_stopped = null;
		SetGoals();
		_fromLobby = false;
		// The places that everyone starts at are looked for as soon as they're in
		Phase = MatchPhase.Play;
		(_leader, _warned, _hurries) = (Team.None, false, false);
		TendFighters();
	}

	void ForgetScores()
	{
		(AlliesScore, AxisScore, WinnerTeam, Winner) = (0, 0, 0, Guid.Empty);
		Scores.Clear();
		Deaths.Clear();
		Kills.Clear();
		Assists.Clear();
		_hurtBy.Clear();
		_bodies.Clear();
		ForgetDeeds();
	}

	/// <summary>Someone has won, or the time is up.</summary>
	void Finish()
	{
		if ( Phase != MatchPhase.Play ) return;
		Phase = MatchPhase.Over;
		_next = OverTime;
		if ( IsTeams )
		{
			WinnerTeam = (int)(AlliesScore == AxisScore ? Team.None : AlliesScore > AxisScore ? Team.Allies : Team.Axis);
			JudgeMatch();
			AnnounceEnd();
			return;
		}
		var best = Everyone().OrderByDescending( x => x.Score ).Take( 2 ).ToArray();
		bool tie = best.Length == 0 || best.Length > 1 && best[0].Score == best[1].Score;
		Winner = tie ? Guid.Empty : best[0].Id;
		JudgeMatch();
		AnnounceEnd();
	}

	void Stop()
	{
		Phase = MatchPhase.Off;
		ForgetRounds();
		ForgetFighters();
		ForgetScores();
	}

}

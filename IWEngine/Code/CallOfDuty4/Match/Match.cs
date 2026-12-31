namespace IWEngine.CallOfDuty4;

public enum MatchPhase { Off, Play, Over }
public enum MatchMode { [Title( "Team Deathmatch" )] TeamDeathmatch, [Title( "Free-for-all" )] FreeForAll, [Title( "Extra (if installed)" )] Extra, [Title( "Domination" )] Domination, [Title( "Search and Destroy" )] SearchAndDestroy, [Title( "Sabotage" )] Sabotage, [Title( "Headquarters" )] Headquarters }
public enum SkillLevel { Easy, Normal, Hard }

/// <summary>A match like in the game's multiplayer. The host runs it, everyone else gets told.</summary>
[Hide]
public sealed partial class Match : GameObjectSystem<Match>, Component.IDamageable.IEvents
{
	// Not saved, so that nobody's next game starts with a war
	[Title( "Match" ), Group( "Call of Duty 4" ), Order( -12 )]
	[ConVar( "cod4.match", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Start a match with the rules of Call of Duty 4. Turn it off to stop. Best on one of its maps, which the lobby takes everyone to." )]
	public static bool Enabled { get; set; }

	[Title( "Game Type" ), Group( "Call of Duty 4" ), Order( -11 )]
	[ConVar( "cod4.gametype", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Team Deathmatch two sides fight each other, in Free-for-all everyone is on their own. Extra is for a game type that someone added." )]
	public static MatchMode Mode { get; set; }

	[Title( "Time Limit" ), Group( "Call of Duty 4" ), Order( -10 ), Range( 0, 60 ), Step( 1 )]
	[ConVar( "cod4.time_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Minutes that a match takes, or 0 to go on until someone has the score." )]
	public static int TimeLimit { get; set; } = 10;

	[Title( "Score Limit" ), Group( "Call of Duty 4" ), Order( -9 ), Range( 0, 1500 ), Step( 50 )]
	[ConVar( "cod4.score_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The score that wins, or 0 for the original's: 500 for a team and 1000 for someone alone. A kill is worth 10 or 5." )]
	public static int ScoreLimit { get; set; }

	[Title( "Bots" ), Group( "Call of Duty 4" ), Order( -8 ), Range( 0, 16 ), Step( 1 )]
	[ConVar( "cod4.bots", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How many soldiers join a match who fight by themselves." )]
	public static int BotCount { get; set; } = 7;

	[Title( "Bot Skill" ), Group( "Call of Duty 4" ), Order( -7 )]
	[ConVar( "cod4.bot_skill", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How fast and how well soldiers aim who fight by themselves." )]
	public static SkillLevel BotSkill { get; set; } = SkillLevel.Normal;

	[Title( "Friendly Fire" ), Group( "Call of Duty 4" ), Order( -6 )]
	[ConVar( "cod4.friendly_fire", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Team Deathmatch, let people hurt their own team." )]
	public static bool FriendlyFire { get; set; }

	[Title( "Match Weapons" ), Group( "Call of Duty 4" ), Order( -4 )]
	[ConVar( "cod4.classic_weapons", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, have only a gun, a pistol and grenades, with the keys of the original: C crouches, Ctrl lies down, Shift sprints, V uses the knife, G throws a grenade, T throws the other one and F picks up." )]
	public static bool ClassicRules { get; set; } = true;

	[Title( "Match HUD" ), Group( "Call of Duty 4" ), Order( -3 )]
	[ConVar( "cod4.hud", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show the screen of the original game instead of Sandbox's." )]
	public static bool ClassicHud { get; set; } = true;

	const float OverTime = 10;

	public MatchPhase Phase { get => (MatchPhase)SentPhase; private set => SentPhase = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentPhase { get; set; }
	/// <summary>How it's played right now, as the setting may be for the next one already.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsTeams { get; private set; }
	[Sync( SyncFlags.FromHost )] int SentMode { get; set; }
	internal MatchMode Played => (MatchMode)SentMode;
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
	int Limit => IsExtra ? int.MaxValue : LimitIn( Played );
	/// <summary>What the original plays to.</summary>
	static int UsualLimit( MatchMode mode ) => mode switch { MatchMode.FreeForAll => 1000, MatchMode.Domination or MatchMode.Headquarters => 300, MatchMode.SearchAndDestroy => 4, MatchMode.Sabotage => 1, _ => 500 };
	static int[] LimitsOf( MatchMode mode ) => mode switch { MatchMode.Domination or MatchMode.Headquarters => [0, 100, 200, 300, 400, 500], MatchMode.SearchAndDestroy => [0, 1, 2, 3, 4, 6], MatchMode.Sabotage => [0, 1, 2, 3], _ => [] };
	/// <summary>A limit that was set for another way to play means nothing in this one.</summary>
	static int LimitIn( MatchMode mode )
	{
		if ( ScoreLimit <= 0 ) return UsualLimit( mode );
		return LimitsOf( mode ) is { Length: > 0 } fits ? fits.Contains( ScoreLimit ) ? ScoreLimit : UsualLimit( mode ) : ScoreLimit >= 50 ? ScoreLimit : UsualLimit( mode );
	}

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
		Listen( Stage.StartUpdate, -1004, ReadGuns, "Call of Duty 4 gun menu" );
		Listen( Stage.StartUpdate, -1003, ReadLobby, "Call of Duty 4 lobby" );
		Listen( Stage.StartUpdate, -1002, ReadMenu, "Call of Duty 4 menu" );
		Listen( Stage.StartUpdate, -1001, TellWishes, "Call of Duty 4 players" );
		Listen( Stage.FinishUpdate, 1000, ReleaseKeys, "Call of Duty 4 lobby" );
		Listen( Stage.StartFixedUpdate, -1001, HoldKeys, "Call of Duty 4 lobby" );
		Listen( Stage.FinishFixedUpdate, 1000, ReleaseKeys, "Call of Duty 4 lobby" );
		Listen( Stage.StartUpdate, -999, HoldDead, "Call of Duty 4 match" );
		Listen( Stage.StartUpdate, -1000, ReadKeys, "Call of Duty 4 keys" );
		Listen( Stage.StartFixedUpdate, -1000, Silence, "Call of Duty 4 keys" );
		Listen( Stage.StartUpdate, 0, Breathe, "Call of Duty 4 breath" );
		Listen( Stage.StartUpdate, 1, HearStart, "Call of Duty 4 announcer" );
		Listen( Stage.StartUpdate, 2, TendCareer, "Call of Duty 4 career" );
		Listen( Stage.StartUpdate, 3, () => ShowExtra(), "Call of Duty 4 extra" );
		Listen( Stage.FinishUpdate, 900, () => ViewExtra(), "Call of Duty 4 extra" );
		Listen( Stage.StartFixedUpdate, 0, Run, "Call of Duty 4 match" );
		Listen( Stage.FinishUpdate, -10, Greet, "Call of Duty 4 match" );
		Listen( Stage.PrepareRender, 0, Draw, "Call of Duty 4 display" );
		Listen( Stage.PrepareRender, 2, DrawGuns, "Call of Duty 4 gun menu" );
		Listen( Stage.PrepareRender, 3, DrawLoading, "Call of Duty 4 loading" );
		Listen( Stage.PrepareRender, 4, DrawLobby, "Call of Duty 4 lobby" );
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
				if ( IsExtra ) TendExtra();
				else
				{
					TendGoals();
					TendNews();
				}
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
		IsTeams = PlayedMode != MatchMode.FreeForAll;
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
		BeginExtra();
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
		if ( IsExtra )
		{
			FinishExtra();
			return;
		}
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

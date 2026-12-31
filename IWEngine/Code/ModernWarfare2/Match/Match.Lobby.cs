using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

public enum LobbyKey { F1, F2, F4, F6, F7, F8, F9, F10 }

// Where everyone gets together, the host picks a map and starts
public sealed partial class Match
{
	[Title( "Lobby Key" ), Group( "Modern Warfare 2" ), Order( -13 )]
	[ConVar( "mw2.lobby_key", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The key that opens the lobby, where the host picks the map and starts the match for everyone. In the editor, F10 always does too." )]
	public static LobbyKey OpensLobby { get; set; } = LobbyKey.F9;

	const string StartScene = "scenes/sandbox.scene", FirstMap = "terminal", LobbySong = "music_mainmenu_mp";
	const int LobbyWait = 3, MostShown = 18;
	/// <summary>How long those who are done wait for everyone else to have the map.</summary>
	const float LongestLoad = 90;

	/// <summary>The host has it open, so everyone is in it.</summary>
	[Sync( SyncFlags.FromHost )] bool LobbyOpen { get; set; }
	[Sync( SyncFlags.FromHost )] string LobbyMap { get; set; } = FirstMap;
	/// <summary>Seconds until it starts, or below zero.</summary>
	[Sync( SyncFlags.FromHost )] int LobbyCount { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, bool> LobbyReady { get; set; } = new();

	/// <summary>Goes along to the next map, on the host.</summary>
	static bool _fromLobby;
	/// <summary>Who has the whole map by now.</summary>
	readonly HashSet<Guid> _arrived = [];
	MapFiller _ownMap;
	RealTimeSince _sinceOwnMap = 0;
	bool _wasOpen, _leaving, _hidesForMap;
	RealTimeUntil _lobbyStep;
	/// <summary>How fast time went before a menu stopped it.</summary>
	float? _speed;

	LobbyScreen _lobby;
	SoundHandle _lobbySong;

	/// <summary>What someone would choose who is good at the same as that soldier.</summary>
	static GunKind GunFor( SoldierKind who )
	{
		var set = Mount.Soldiers.Where( x => x.Set == who.Set ).ToArray();
		return GunKind.Choices.Select( x => Mount.GetGun( x ) ).FirstOrDefault( x => SoldierKind.Fitting( set, x ) == who ) ?? Mount.GetGun( GunKind.Choices[0] );
	}

	bool IsInLobby => _lobby.IsValid();
	static bool IsAlone => Networking.IsHost && Connection.All.Count <= 1;
	internal static Guid MyId => Connection.Local?.Id ?? Guid.Empty;
	static bool IsReadyIn( Match match, Connection someone ) => someone.IsHost || match.LobbyReady.GetValueOrDefault( someone.Id );
	static MapKind LobbyKind( string map ) => MapKind.Find( map ) ?? MapKind.All[0];

	[ConCmd( "mw2.lobby", Help = "Open or close the Modern Warfare 2 lobby." )]
	public static void ToggleLobby()
	{
		if ( Current is not { } match ) return;
		if ( match.IsInLobby ) match.LeaveLobby();
		else OpenLobby();
	}

	/// <summary>A button in the pause menu, as keys can be taken by something else. Every one of these mounts has its own there.</summary>
	[PauseAction( "Modern Warfare 2 Lobby", Icon = "groups", Order = 12, DismissOnPress = true, Tooltip = "Pick a map and the rules, and start the game for everyone." )]
	public static void OpenLobby() => _ = OpenLobbyAsync();

	static async Task OpenLobbyAsync()
	{
		if ( await GameMount.ReadyAsync() is null ) Mount?.LogWarning( "Modern Warfare 2 Lobby: the game wasn't found on this computer" );
		else if ( Current is { IsInLobby: false } own && (Networking.IsHost || own.LobbyOpen) ) own.EnterLobby();
	}

	void EnterLobby()
	{
		if ( IsInLobby || Mount is not { IsMounted: true } mount || Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( IsMenuOpen ) CloseMenu();
		if ( IsGunMenuOpen ) CloseGuns();
		if ( Networking.IsHost )
		{
			LobbyMap = Scene.GetAllComponents<MapFiller>().FirstOrDefault()?.Map ?? LobbyMap;
			LobbyReady.Clear();
			LobbyCount = -1;
			LobbyOpen = _wasOpen = true;
		}
		_lobby = LobbyScreen.Open( Scene, Mount, _ => Click(), who => GunFor( (SoldierKind)who ), Scroll );
		_leaving = false;
		Go( Page.Lobby );
		_lobbySong = mount.Sounds?.PlayFlat( LobbySong );
		KeepTime();
	}

	/// <summary>The host takes everyone along.</summary>
	void LeaveLobby()
	{
		if ( Networking.IsHost ) (LobbyOpen, _wasOpen, LobbyCount) = (false, false, -1);
		else if ( LobbyReady.GetValueOrDefault( MyId ) ) Register( false );
		CloseMenu();
		if ( _lobby.IsValid() ) _lobby.GameObject.Destroy();
		_lobby = null;
		_lobbySong?.Stop( 0.5f );
		_lobbySong = null;
		Input.Suppressed = false;
		HideSandbox( false );
		KeepTime();
	}

	/// <summary>A match that's going on stands still for someone who's alone, until somebody joins.</summary>
	void KeepTime()
	{
		bool stops = (IsMenuOpen && !IsAt( Page.Strike ) || IsInLobby) && Phase != MatchPhase.Off && IsAlone;
		if ( stops == _speed is not null ) return;
		if ( stops )
		{
			_speed = Scene.TimeScale;
			Scene.TimeScale = 0;
			return;
		}
		Scene.TimeScale = _speed.Value;
		_speed = null;
	}

	void HoldKeys()
	{
		if ( IsMenuOpen || IsInLobby || IsGunMenuOpen || _remote is not null ) Input.Suppressed = true;
	}

	bool _wasRemote;

	void ReleaseKeys()
	{
		if ( IsMenuOpen || IsInLobby || IsGunMenuOpen || _remote is not null || _wasRemote ) Input.Suppressed = false;
		_wasRemote = _remote is not null;
	}

	public override void Dispose()
	{
		_lobbySong?.Stop();
		Career.Save( true );
		base.Dispose();
	}

	/// <summary>Goes before everything else that looks at the keys.</summary>
	void ReadLobby()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		SayArrived();
		KeepTime();
		if ( _overlay.IsOpen || _overlay.IsPauseMenuOpen ) return;
		// The editor keeps some of these keys to itself, like F9 for its scene compiler
		if ( Input.Keyboard.Pressed( OpensLobby.ToString() ) || Application.IsEditor && OpensLobby != LobbyKey.F10 && Input.Keyboard.Pressed( "F10" ) ) ToggleLobby();
		// Everyone else follows the host in and out, but may leave earlier
		if ( !Networking.IsHost && LobbyOpen != _wasOpen )
		{
			_wasOpen = LobbyOpen;
			if ( LobbyOpen ) OpenLobby();
			else if ( IsInLobby ) LeaveLobby();
		}
		if ( Networking.IsHost ) CountDown();
		if ( IsInLobby ) ReadSecret();
	}

	/// <summary>The maps that this installation has.</summary>
	static MapKind[] LobbyMaps => MapKind.All.Where( x => Mount?.HasZone( x.Zone ) == true ).ToArray();
	static string YesOrNo( bool yes ) => yes ? "On" : "Off";
	static string GameOrOwn( bool game ) => game ? "Modern Warfare 2" : "s&box";
	static int After( int[] steps, int now ) => steps.FirstOrDefault( x => x > now, steps[0] );

	/// <summary>Who fights on a map.</summary>
	static MapSides SidesOf( MapKind map ) => Mount is { } mount ? MapSides.Of( mount, map ) : null;

	MenuRow[] LobbyRows =>
	[
		.. Networking.IsHost ? new MenuRow[]
		{
			LobbyCount < 0 ? new( Words( "MENU_START_GAME_CAPS", "START GAME" ), () => (LobbyCount, _lobbyStep) = (LobbyWait, 1) ) : new( "CANCEL", () => LobbyCount = -1 ),
			new( Words( "MENU_CHANGE_MAP_CAPS", "CHANGE MAP" ), () => Go( Page.Maps, 0, Math.Max( 0, Array.FindIndex( LobbyMaps, x => x.Id == LobbyMap ) ) ), Works: LobbyCount < 0, More: true ),
			new( "GAME TYPE", () => (Mode, ScoreLimit) = (NextMode, 0), TitleOfMode( PlayedMode ), AboutMode( PlayedMode ), Works: LobbyCount < 0 ),
			new( Words( "MENU_GAME_SETUP_CAPS", "GAME SETUP" ), () => Go( Page.Options ), Works: LobbyCount < 0, More: true )
		} : [new( LobbyReady.GetValueOrDefault( MyId ) ? "NOT READY" : "READY", () => Register( !LobbyReady.GetValueOrDefault( MyId ) ) )],
		CreateRow, new( Words( "MPUI_CHOOSE_CLASS_CAP", "CHOOSE CLASS" ), () => Go( Page.Choose, 0, OpenClass ), More: true ), StreaksRow, CardRow, ChallengesRow, BarracksRow,
		new( "TEAM", () => (MyTeam, _nextTell) = ((MyTeam + 1) % 3, 0), TeamTitles[Math.Clamp( MyTeam, 0, 2 )], "The side that you're on when teams fight each other.", Line: true ),
		new( "PLAYER MODEL", () => Go( Page.People, 0, MyLook ), Works: SoldierSystem.Looks, More: true ),
		new( Words( "MENU_OPTIONS_CAPS", "OPTIONS" ), () => Go( Page.Settings ), More: true ),
		new( Words( "MENU_INVITE_CAPS", "INVITE" ), () => Game.Overlay.ShowFriendsList( new Sandbox.Modals.FriendsListModalOptions { ShowOnlineMembers = true, ShowOfflineMembers = false } ), Line: true )
	];

	MenuRow[] MapRows => LobbyMaps.Select( x => new MenuRow( x.Title, () =>
	{
		if ( Networking.IsHost ) LobbyMap = x.Id;
		Back();
	}, Id: x.Id, Has: x.Id == LobbyMap, Value: x.Id == LobbyMap ? "*" : null ) ).ToArray();

	static MenuRow[] OptionRows =>
	[
		new( "Time Limit", () => TimeLimit = After( [0, 5, 10, 15, 20, 30], TimeLimit ), TimeLimit == 0 ? "None" : $"{TimeLimit} min", HasRoundsIn( PlayedMode ) ? "The rounds of this game type have their own time." : "How long a match takes.", Works: !HasRoundsIn( PlayedMode ) ),
		new( "Score Limit", () => ScoreLimit = After( LimitsOf( PlayedMode ), ScoreLimit ), ScoreLimit == 0 ? $"Original ({UsualLimit( PlayedMode )})" : ScoreLimit.ToString(), "The score that wins the match." ),
		new( "Bots", () => BotCount = After( [0, 1, 3, 5, 7, 9, 11, 13, 15, 17], BotCount ), BotCount.ToString(), "Soldiers who fight by themselves, on both sides." ),
		new( "Bot Skill", () => BotSkill = (SkillLevel)(((int)BotSkill + 1) % 3), BotSkill.ToString(), "How fast and how well they aim." ),
		new( "Hardcore", () => Hardcore = !Hardcore, YesOrNo( Hardcore ), "Everyone has 30 health that doesn't come back, friendly fire hurts, and there's hardly anything on the screen.", Line: true ),
		new( "Friendly Fire", () => FriendlyFire = !FriendlyFire, YesOrNo( FriendlyFire || Hardcore ), "Shots hurt the own team too.", Works: !Hardcore ),
		new( "Killcam", () => HasKillcam = !HasKillcam, YesOrNo( HasKillcam ), "Shows players how they were killed, through the eyes of whoever did it, and the last kill of the match to everyone." ),
		new( "Perks", () => HasPerks = !HasPerks, YesOrNo( HasPerks ), "Classes come with their perks.", Line: true ),
		new( "Killstreaks", () => HasStreaks = !HasStreaks, YesOrNo( HasStreaks ), "Kills in a row bring the three rewards that each player has picked." ),
		new( "Deathstreaks", () => HasDeathstreaks = !HasDeathstreaks, YesOrNo( HasDeathstreaks ), "Those who die several times in a row get the help that's in their class." ),
		new( "Everything Unlocked", () => EverythingOpen = !EverythingOpen, YesOrNo( EverythingOpen ), "Everyone can use every weapon, attachment, perk and killstreak, whatever their level is." ),
		new( "Weapons", () => ClassicRules = !ClassicRules, GameOrOwn( ClassicRules ), "Modern Warfare 2 gives everyone what is in their class. s&box lets them keep their Sandbox weapons too.", Line: true ),
		new( "Movement", () => SoldierSystem.MovesInMatch = !SoldierSystem.MovesInMatch, GameOrOwn( SoldierSystem.MovesInMatch ), "Modern Warfare 2 has its own speeds and lets you sprint, climb and lie down. s&box moves like Sandbox does." ),
		new( "Player Models", () => SoldierSystem.Looks = !SoldierSystem.Looks, GameOrOwn( SoldierSystem.Looks ), "Modern Warfare 2 shows everyone as a soldier with the original animations. s&box shows their own avatars." )
	];

	MenuRow[] PeopleRows => Enumerable.Range( 0, Sorts.Length + 1 ).Select( x => new MenuRow( TitleOf( SortOf( x ) ), () =>
	{
		(MyLook, _nextTell) = (x, 0);
		Back();
	}, Has: x == MyLook, Value: x == MyLook ? "*" : null ) ).ToArray();

	/// <summary>Everyone says whether they're ready.</summary>
	[Rpc.Host]
	static void Register( bool ready )
	{
		if ( Current is { LobbyOpen: true } match ) match.LobbyReady[Rpc.Caller?.Id ?? MyId] = ready;
	}

	void CountDown()
	{
		if ( !LobbyOpen || LobbyCount < 0 || !_lobbyStep ) return;
		_lobbyStep = 1;
		if ( --LobbyCount < 0 ) StartLobby();
	}

	/// <summary>Take everyone to the map that was picked. The scene starts anew, the same way as when Sandbox is started on it.</summary>
	async void StartLobby()
	{
		if ( MapKind.Find( LobbyMap ) is not { } kind || _leaving ) return;
		bool same = Scene.GetAllComponents<MapFiller>().Any( x => x.Map == kind.Id && x.IsFilled );
		LeaveLobby();
		if ( Phase != MatchPhase.Off ) Stop();
		if ( same )
		{
			Enabled = true;
			return;
		}
		_leaving = _fromLobby = true;
		_arrived.Clear();
		LaunchArguments.Map = kind.FullPath;
		var options = new SceneLoadOptions { ShowLoadingScreen = true };
		options.SetScene( StartScene );
		// Not the one that doesn't wait, which looks for the map before it can be found.
		// This object stays the same in the next scene
		bool goes = await Game.ChangeSceneAsync( options );
		_leaving = false;
		if ( goes ) return;
		_fromLobby = false;
		Mount?.LogWarning( $"Couldn't go to {kind.Title}" );
	}

	/// <summary>Let the host know once this computer has all of the map.</summary>
	void SayArrived()
	{
		// The match is off again after the way here
		if ( _fromLobby && Networking.IsHost && !_leaving && Map is not null && !Enabled ) Enabled = true;
		if ( Map is not { IsFilled: true } map || map == _ownMap || !Me.IsValid() ) return;
		_ownMap = map;
		_sinceOwnMap = 0;
		Arrive();
	}

	[Rpc.Host]
	static void Arrive() => Current?._arrived.Add( Rpc.Caller?.Id ?? MyId );

	/// <summary>Whether nobody is still loading. The match starts without those who take very long.</summary>
	bool IsEveryoneHere => !_fromLobby || !_leaving && Map is not null && _ownMap == Map && (_sinceOwnMap > LongestLoad || Connection.All.All( x => _arrived.Contains( x.Id ) ));

	/// <summary>The game's own picture for a map that isn't there yet.</summary>
	void DrawLoading()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !ClassicHud || !Scene.Camera.IsValid() || Mount is not { IsMounted: true } mount ) return;
		var filler = Scene.GetAllComponents<MapFiller>().FirstOrDefault( x => !x.IsFilled );
		bool waits = filler is null && Networking.IsHost && _fromLobby && Phase == MatchPhase.Off && Map is not null;
		if ( filler is null && !waits )
		{
			if ( _hidesForMap && Phase == MatchPhase.Off ) HideSandbox( false );
			_hidesForMap = false;
			return;
		}
		if ( MapKind.Find( (filler ?? Map).Map ) is not { } kind ) return;
		_hidesForMap = true;
		HideSandbox( true );
		using var hud = Scene.Camera.BeginHud();
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black );
		Cover( hud, Mount, kind.Picture );
		Shade( hud, new Rect( 0, 430 * Unit, Screen.Width, 50 * Unit ), Color.Black.WithAlpha( 0.6f ) );
		Write( hud, mount, kind.Title, 16 * Unit, 455 * Unit, 28 * Unit, Color.White, 0 );
		Write( hud, mount, waits ? "Waiting for other players" : "Loading", Screen.Width - 16 * Unit, 455 * Unit, 18 * Unit, Gold, 1 );
	}

	void DrawLobby()
	{
		if ( !IsInLobby || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		HideSandbox( true );
		using var hud = Scene.Camera.BeginHud();
		_lobby.Person = IsAt( Page.People ) ? PersonInLobby() : null;
		DrawMenu( hud, mount );
		DrawCredit( hud, mount, 78, Screen.Width / 2 );
	}

	/// <summary>The map that was picked at the lower left, and everyone who's here along the right side.</summary>
	void DrawLobbySide( Painter hud, GameMount mount, MenuRow row )
	{
		float unit = Unit;
		var map = LobbyKind( LobbyMap );
		if ( LobbyRows.Length <= 13 )
		{
			var room = AtLeft( 0, 312, RowsWide, 122 );
			Picture( hud, map.Picture, room, Color.White );
			void strip( Painter hud, float y, string text, Color back, Color color )
			{
				Shade( hud, AtLeft( 0, y, RowsWide, 20 ), back );
				Write( hud, mount, text, (RowsWide - 4) * unit, (y + 10) * unit, TextSize * unit, color, 1 );
			}
			strip( hud, 312, TitleOfMode( PlayedMode ), Color.Black.WithAlpha( 0.5f ), Color.White );
			if ( Hardcore ) strip( hud, 332, "Hardcore", new Color( 1, 0, 0, 0.25f ), Color.White );
			strip( hud, 414, map.Title, Color.Black.WithAlpha( 0.5f ), Color.White );
		}
		else Write( hud, mount, $"{TitleOfMode( PlayedMode )}, {map.Title}", (RowsWide - 4) * unit, 440 * unit, SmallSize * unit, Dim, 1 );

		var everyone = Connection.All.OrderByDescending( x => x.IsHost ).ThenBy( x => x.ConnectionTime ).ToArray();
		Shade( hud, AtRight( -272, 0, 272, 20 ), Color.Black );
		Write( hud, mount, $"{everyone.Length} / {Math.Max( everyone.Length, Networking.MaxPlayers )} players{(BotCount > 0 ? $", {BotCount} bots ({BotSkill})" : "")}", Screen.Width - 266 * unit, 10 * unit, SmallSize * unit, Dim, 0 );
		float y = 28;
		foreach ( var someone in everyone.Take( MostShown ) )
		{
			var place = AtRight( -272, y, 272, 19 );
			Shade( hud, place, Color.Black.WithAlpha( 0.25f ) );
			Shade( hud, new Rect( place.Left, place.Top, 3 * unit, place.Height ), IsReadyIn( this, someone ) ? AlliesColor : AxisColor );
			Write( hud, mount, Levels.GetValueOrDefault( someone.Id, 1 ).ToString(), place.Left + 18 * unit, place.Center.y, SmallSize * unit, Dim, 0.5f );
			PictureIn( hud, RankIconOf( someone.Id ), new Rect( place.Left + 32 * unit, place.Top + unit, 17 * unit, 17 * unit ), Color.White );
			Write( hud, mount, Fit( mount, someone.DisplayName, TextSize * unit, 170 * unit ), place.Left + 54 * unit, place.Center.y, TextSize * unit, someone == Connection.Local ? MenuGold : Color.White, 0 );
			if ( someone.IsHost ) Write( hud, mount, "Host", place.Right - 6 * unit, place.Center.y, SmallSize * unit, Dim, 1 );
			y += 20;
		}
		DrawCard( hud, mount, MyId, Connection.Local?.DisplayName ?? "", Screen.Width - 216 * unit, 424 * unit );
		if ( row?.About is { } about ) Paragraph( hud, mount, about, Screen.Width / 2 - 90 * unit, 60 * unit, 230 * unit, SmallSize * unit, Dim );
		var state = LobbyCount >= 0 ? $"Match begins in {LobbyCount}" : Networking.IsHost ? "" : LobbyOpen ? "Waiting for the host" : "The host isn't in the lobby";
		WriteBig( hud, mount, state, Screen.Width / 2 + 20 * unit, 30 * unit, TitleSize * unit, MenuGold, 0.5f );
	}

	void DrawMapSide( Painter hud, GameMount mount, MenuRow row )
	{
		if ( row?.Id is not { } id || MapKind.Find( id ) is not { } kind ) return;
		float unit = Unit, wide = MathF.Min( 420, Screen.Width / unit - 300 );
		var room = AtRight( -wide - 16, 40, wide, wide * 0.5625f );
		Shade( hud, room.Grow( unit ), Color.White.WithAlpha( 0.35f ) );
		Picture( hud, kind.Picture, room, Color.White );
		Shade( hud, new Rect( room.Left, room.Bottom - 26 * unit, room.Width, 26 * unit ), Color.Black.WithAlpha( 0.6f ) );
		WriteBig( hud, mount, kind.Title, room.Left + 8 * unit, room.Bottom - 13 * unit, TitleSize * unit, Color.White, 0 );
		if ( SidesOf( kind ) is { } sides ) Write( hud, mount, $"{SoldierKind.NationTitle( sides.Allies )} against {SoldierKind.NationTitle( sides.Axis )}", room.Left, room.Bottom + 14 * unit, SmallSize * unit, Dim, 0 );
	}

	void DrawPersonSide( Painter hud, GameMount mount )
	{
		if ( IsInLobby && SoldierSystem.Looks && _lobby.View is { IsValid: true } person ) hud.Texture( person, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White );
	}

	/// <summary>Who the lobby shows: whoever is pointed at, or what the player will probably be.</summary>
	SoldierKind PersonInLobby()
	{
		if ( Mount is not { } mount ) return null;
		var gun = mount.GetGun( $"{MyKit.Gun}_mp" );
		return (SortOf( Top.Choice ) is { } sort ? SoldierKind.Fitting( sort, gun ) : null) ?? SoldierKind.Fitting( MapSides.Of( mount, LobbyKind( LobbyMap ) ).SoldiersOf( mount, MyTeam == 2 ? Team.Axis : Team.Allies ), gun );
	}
}

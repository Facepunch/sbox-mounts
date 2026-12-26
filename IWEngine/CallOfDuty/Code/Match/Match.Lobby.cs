namespace CallOfDuty;

public enum LobbyKey { F1, F2, F4, F6, F7, F8, F10 }

// Where everyone gets together, the host picks a map and starts
public sealed partial class Match
{
	enum LobbyPage { Main, Maps, Modes, Options, People }
	sealed record LobbyChoice( string Text, string About, Action Pick, string Value = null, bool Works = true );

	[Title( "Lobby Key" ), Group( "Call of Duty" ), Order( -13 )]
	[ConVar( "cod.lobby_key", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The key that opens the lobby, where the host picks the map and starts the match for everyone. In the editor, F10 always does too." )]
	public static LobbyKey OpensLobby { get; set; } = LobbyKey.F7;

	const string StartScene = "scenes/sandbox.scene", FirstMap = "mp_carentan", LobbySong = "music_mainmenu_mp", MoveSound = "mouse_over", PickSound = "mouse_click";
	const int LobbyWait = 3, MostShown = 4;
	/// <summary>How long those who are done wait for everyone else to have the map.</summary>
	const float LongestLoad = 90;
	const float LobbyLeft = 40, LobbyTop = 92, LobbyEnd = 452, LobbyWide = 262, LobbyRight = 350, LobbyEdge = 605;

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
	bool _wasOpen, _agreesInLobby = true, _leaving, _hidesForMap;
	RealTimeUntil _lobbyStep;
	/// <summary>How fast time went before a menu stopped it.</summary>
	float? _speed;

	LobbyScreen _lobby;
	LobbyPage _lobbyPage;
	int _lobbyChoice, _lobbyWay;
	Vector2 _lobbyMouse;
	SoundHandle _lobbySong;

	bool IsInLobby => _lobby.IsValid();
	static bool IsAlone => Networking.IsHost && Connection.All.Count <= 1;
	internal static Guid MyId => Connection.Local?.Id ?? Guid.Empty;
	static bool IsReadyIn( Match match, Connection someone ) => someone.IsHost || match.LobbyReady.GetValueOrDefault( someone.Id );
	static MapKind LobbyKind( string map ) => MapKind.Find( map ) ?? MapKind.All[0];

	[ConCmd( "cod.lobby", Help = "Open or close the Call of Duty lobby." )]
	public static void ToggleLobby()
	{
		if ( Current is not { } match ) return;
		if ( match.IsInLobby ) match.LeaveLobby();
		else OpenLobby();
	}

	/// <summary>A button in the pause menu, as keys can be taken by something else. Every one of these mounts has its own there.</summary>
	[PauseAction( "Call of Duty Lobby", Icon = "groups", Order = 10, DismissOnPress = true, Tooltip = "Pick a map and the rules, and start the game for everyone." )]
	public static void OpenLobby() => _ = OpenLobbyAsync();

	static async Task OpenLobbyAsync()
	{
		if ( await GameMount.ReadyAsync() is null ) Mount?.LogWarning( "Call of Duty Lobby: the game wasn't found on this computer" );
		else if ( Current is { IsInLobby: false } own && (Networking.IsHost || own.LobbyOpen) ) own.EnterLobby();
	}

	void EnterLobby()
	{
		if ( IsInLobby || Mount is not { IsMounted: true } mount || Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( IsMenuOpen ) CloseMenu();
		if ( Networking.IsHost )
		{
			LobbyMap = Scene.GetAllComponents<MapFiller>().FirstOrDefault()?.Map ?? LobbyMap;
			LobbyReady.Clear();
			LobbyCount = -1;
			LobbyOpen = _wasOpen = true;
		}
		_lobby = LobbyScreen.Open( Scene );
		_leaving = false;
		Show( LobbyPage.Main );
		_lobbySong = mount.Sounds?.PlayFlat( LobbySong );
		KeepTime();
	}

	/// <summary>The host takes everyone along.</summary>
	void LeaveLobby()
	{
		if ( Networking.IsHost ) (LobbyOpen, _wasOpen, LobbyCount) = (false, false, -1);
		else if ( LobbyReady.GetValueOrDefault( MyId ) ) Register( false );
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
		bool stops = (IsMenuOpen || IsInLobby) && Phase != MatchPhase.Off && IsAlone;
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
		if ( IsMenuOpen || IsInLobby ) Input.Suppressed = true;
	}

	void ReleaseKeys()
	{
		if ( IsMenuOpen || IsInLobby ) Input.Suppressed = false;
	}

	public override void Dispose()
	{
		_lobbySong?.Stop();
		base.Dispose();
	}

	void Show( LobbyPage page, int choice = 0 )
	{
		_lobbyPage = page;
		_lobbyChoice = choice;
		_agreesInLobby = true;
		_lobbyMouse = Mouse.Position;
	}

	/// <summary>Goes before everything else that looks at the keys.</summary>
	void ReadLobby()
	{
		Expansion.Update( Scene );
		TendRank();
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		SayArrived();
		KeepTime();
		if ( _overlay.IsOpen || _overlay.IsPauseMenuOpen ) return;
		// The editor keeps some of these keys to itself
		if ( Input.Keyboard.Pressed( OpensLobby.ToString() ) || Application.IsEditor && OpensLobby != LobbyKey.F10 && Input.Keyboard.Pressed( "F10" ) ) ToggleLobby();
		// Everyone else follows the host in and out, but may leave earlier
		if ( !Networking.IsHost && LobbyOpen != _wasOpen )
		{
			_wasOpen = LobbyOpen;
			if ( LobbyOpen ) OpenLobby();
			else if ( IsInLobby ) LeaveLobby();
		}
		if ( Networking.IsHost ) CountDown();
		if ( !IsInLobby ) return;
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			GoBackInLobby();
			if ( !IsInLobby ) return;
		}
		ReadSecret();
		MoveInLobby();
		if ( IsInLobby ) Input.Suppressed = true;
	}

	void GoBackInLobby()
	{
		Mount?.Sounds?.PlayFlat( PickSound );
		if ( Networking.IsHost && LobbyCount >= 0 ) LobbyCount = -1;
		else if ( _lobbyPage == LobbyPage.Main ) LeaveLobby();
		else Show( LobbyPage.Main );
	}

	void MoveInLobby()
	{
		int count = LobbyChoices.Length;
		int way = (Input.Down( "Backward" ) || Input.Keyboard.Down( "DOWN" ) ? 1 : 0) - (Input.Down( "Forward" ) || Input.Keyboard.Down( "UP" ) ? 1 : 0), step = way == _lobbyWay ? 0 : way;
		bool agrees = Input.Down( "Jump" ) || Input.Keyboard.Down( "ENTER" ), picks = agrees && !_agreesInLobby;
		(_lobbyWay, _agreesInLobby) = (way, agrees);
		if ( step != 0 ) PointInLobby( (_lobbyChoice + step + count) % count );
		if ( Mouse.Position != _lobbyMouse )
		{
			_lobbyMouse = Mouse.Position;
			if ( LobbyUnder( _lobbyMouse ) is { } pointed ) PointInLobby( pointed );
		}
		if ( picks ) PickInLobby();
	}

	void PointInLobby( int choice )
	{
		if ( choice == _lobbyChoice ) return;
		_lobbyChoice = choice;
		Mount?.Sounds?.PlayFlat( MoveSound );
	}

	void PickInLobby()
	{
		if ( LobbyChoices.ElementAtOrDefault( _lobbyChoice ) is not { Works: true } choice ) return;
		Mount?.Sounds?.PlayFlat( PickSound );
		choice.Pick();
	}

	internal void ClickLobby( Vector2 mouse )
	{
		if ( !IsInLobby || LobbyUnder( mouse ) is not { } pointed ) return;
		PointInLobby( pointed );
		PickInLobby();
	}

	/// <summary>The lobby is as wide as the game's own screen, in the middle of wider ones.</summary>
	static float LobbyX( float x ) => Screen.Width / 2 + (x - ScreenWidth / 2) * Unit;
	float LobbyStep => _lobbyPage is LobbyPage.Main or LobbyPage.Options or LobbyPage.Modes ? 23 : MathF.Min( 18, (LobbyEnd - LobbyTop) / LobbyChoices.Length );
	Rect LobbyPlaceOf( int choice ) => new( LobbyX( LobbyLeft - 8 ), (LobbyTop + choice * LobbyStep) * Unit, LobbyWide * Unit, LobbyStep * Unit );

	int? LobbyUnder( Vector2 mouse )
	{
		int count = LobbyChoices.Length;
		for ( int i = 0; i < count; i++ ) if ( LobbyPlaceOf( i ).IsInside( mouse ) ) return i;
		return null;
	}

	/// <summary>The maps that this installation has.</summary>
	static MapKind[] LobbyMaps => MapKind.All.Where( x => Mount?.HasFile( x.File ) == true ).ToArray();
	static string YesOrNo( bool yes ) => yes ? "On" : "Off";
	static string GameOrOwn( bool game ) => game ? "Call of Duty" : "s&box";
	static int After( int[] steps, int now ) => steps.FirstOrDefault( x => x > now, steps[0] );

	/// <summary>Who fights the Germans there.</summary>
	string AlliesOf( MapKind map )
	{
		if ( map.Id != _alliesMap && Mount is { } mount ) (_alliesMap, _allies) = (map.Id, MapFacts.Read( mount, map ).Allies);
		return _allies ?? "american";
	}
	string _alliesMap, _allies;

	LobbyChoice[] LobbyChoices => _lobbyPage switch
	{
		LobbyPage.Main when Networking.IsHost =>
		[
			LobbyCount < 0 ? new( "Start Game", "Take everyone to the map and start the match.", () => (LobbyCount, _lobbyStep) = (LobbyWait, 1) ) : new( "Cancel", "", () => LobbyCount = -1 ),
			new( "Map", "Pick one of the maps.", () => Show( LobbyPage.Maps, Math.Max( 0, Array.FindIndex( LobbyMaps, x => x.Id == LobbyMap ) ) ), LobbyKind( LobbyMap ).Title, LobbyCount < 0 ),
			new( "Game Type", ModeRules.For( LobbyMode ).About, () => Show( LobbyPage.Modes, (int)LobbyMode ), ModeTitle( LobbyMode ), LobbyCount < 0 ),
			new( "Game Options...", "Change the rules for everyone.", () => Show( LobbyPage.Options ), null, LobbyCount < 0 ),
			.. Shared
		],
		LobbyPage.Main => [new( LobbyReady.GetValueOrDefault( MyId ) ? "Not Ready" : "Ready", "Let the host know that you're ready.", () => Register( !LobbyReady.GetValueOrDefault( MyId ) ) ), .. Shared],
		LobbyPage.Maps => [.. LobbyMaps.Select( x => new LobbyChoice( x.Title, "", () => PickMap( x ), x.Id == LobbyMap ? "*" : x.IsNewer ? "United Offensive" : null ) )],
		LobbyPage.Modes when Networking.IsHost => [.. ModeRules.All.Select( x => (Mode: x, Rules: ModeRules.For( x )) ).Select( x => new LobbyChoice( x.Rules.Title, x.Rules.Fits( LobbyKind( LobbyMap ) ) ? x.Rules.About : "This map has no places for it.", () => PickMode( x.Mode ), x.Mode == LobbyMode ? "*" : null, x.Rules.Fits( LobbyKind( LobbyMap ) ) ) )],
		LobbyPage.Options when Networking.IsHost =>
		[
			new( "Time Limit", "How long a match takes.", () => TimeLimit = After( [0, 5, 10, 15, 20, 30], TimeLimit ), TimeLimit == 0 ? "None" : $"{TimeLimit} min" ),
			new( "Score Limit", "The score that wins. The original has its own for every game type.", () => ScoreLimit = After( [0, 3, 5, 10, 25, 50, 75, 100, 150], ScoreLimit ), ScoreLimit == 0 ? "Original" : ScoreLimit.ToString() ),
			new( "Bots", "Soldiers who fight by themselves, on both sides.", () => BotCount = After( [0, 1, 3, 5, 7, 9, 11, 13, 15], BotCount ), BotCount.ToString() ),
			new( "Bot Skill", "How fast and how well they aim.", () => BotSkill = (SkillLevel)(((int)BotSkill + 1) % 3), BotSkill.ToString() ),
			new( "Friendly Fire", "Shots hurt the own team too.", () => FriendlyFire = !FriendlyFire, YesOrNo( FriendlyFire ) ),
			new( "Killcam", "Shows players how they were killed, through the eyes of whoever did it.", () => HasKillcam = !HasKillcam, YesOrNo( HasKillcam ) ),
			new( "Weapons", "Call of Duty gives everyone a gun, a pistol and grenades. s&box lets them keep their Sandbox weapons too.", () => ClassicRules = !ClassicRules, GameOrOwn( ClassicRules ) ),
			.. Mount?.HasExpansion == true ? new LobbyChoice[] { new( "United Offensive", "The rules of the expansion: its weapons to start with, battle ranks, sprinting, smoke grenades, satchel charges and artillery.", () => Expansion.Rules = (ExpansionRules)(((int)Expansion.Rules + 1) % 3), Expansion.Rules switch { ExpansionRules.Always => "Always", ExpansionRules.Never => "Never", _ => "On Its Maps" } ) } : [],
			.. Mount?.HasExpansion == true ? new LobbyChoice[] { new( "Vehicles", "The tanks, cars and flak guns on the maps of United Offensive.", () => HasVehicles = !HasVehicles, YesOrNo( HasVehicles ) ) } : [],
			new( "Movement", "Call of Duty has its own speeds and lets you lie down. s&box moves like Sandbox does.", () => SoldierSystem.MovesInMatch = !SoldierSystem.MovesInMatch, GameOrOwn( SoldierSystem.MovesInMatch ) ),
			new( "Player Models", "Call of Duty shows everyone as a soldier with the original animations. s&box shows their own avatars.", () => SoldierSystem.Looks = !SoldierSystem.Looks, GameOrOwn( SoldierSystem.Looks ) ),
			new( Words( "MENU_BACK", "Back" ), "", () => Show( LobbyPage.Main, 3 ) )
		],
		LobbyPage.People => [PersonRow( 0 ), .. Enumerable.Range( 1, Sorts.Length ).Select( PersonRow )],
		_ => [new( Words( "MENU_BACK", "Back" ), "", () => Show( LobbyPage.Main ) )]
	};

	LobbyChoice PersonRow( int number ) => new( TitleOf( SortOf( number ) ), "", () =>
	{
		MyLook = number;
		_nextTell = 0;
		Show( LobbyPage.Main );
	}, number == MyLook ? "*" : null );

	LobbyChoice[] Shared =>
	[
		new( "Team", "The side that you're on when there are teams.", () => (MyTeam, _nextTell) = ((MyTeam + 1) % 3, 0), TeamTitles[Math.Clamp( MyTeam, 0, 2 )] ),
		new( "Player Model", "Pick who you are. When there are teams, it has to be someone from your side.", () => Show( LobbyPage.People, MyLook ), TitleOf( SortOf( MyLook ) ), SoldierSystem.Looks ),
		new( "Weapon", "The gun that you start with, on either side.", () => (MyGun, _nextTell) = ((MyGun + 1) % GunKind.ChoicesOf( "american", LobbyRules ).Length, 0), GunTitle( MyGun, LobbyRules, MyTeam switch { 1 => [AlliesOf( LobbyKind( LobbyMap ) )], 2 => ["german"], _ => [AlliesOf( LobbyKind( LobbyMap ) ), "german"] } ) ),
		new( "Invite Friends", "Your friends join this lobby, and come along when the match starts.", () => Game.Overlay.ShowFriendsList( new Sandbox.Modals.FriendsListModalOptions { ShowOnlineMembers = true, ShowOfflineMembers = false } ) ),
		new( "Leave Lobby", Networking.IsHost ? "Close the lobby for everyone and go back to Sandbox." : $"Go back to Sandbox. {OpensLobby} opens the lobby again.", LeaveLobby )
	];

	/// <summary>Whether those of United Offensive count on the map that was picked.</summary>
	bool LobbyRules => Expansion.CountsOn( LobbyKind( LobbyMap ) );

	void PickMap( MapKind map )
	{
		if ( Networking.IsHost ) LobbyMap = map.Id;
		Show( LobbyPage.Main, 1 );
	}

	/// <summary>What will be played on the map that was picked. Not every map has places for everything.</summary>
	static MatchMode LobbyMode => Current is { } match && ModeRules.For( Mode ).Fits( LobbyKind( match.LobbyMap ) ) ? Mode : MatchMode.TeamDeathmatch;

	void PickMode( MatchMode mode )
	{
		Mode = mode;
		Show( LobbyPage.Main, 2 );
	}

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
		Cover( hud, kind.Picture );
		Shade( hud, new Rect( 0, 430 * Unit, Screen.Width, 50 * Unit ), Color.Black.WithAlpha( 0.6f ) );
		Write( hud, mount, kind.Title, LobbyX( LobbyLeft ), 455 * Unit, 28 * Unit, Color.White, 0 );
		Write( hud, mount, waits ? "Waiting for other players" : "Loading", LobbyX( LobbyEdge ), 455 * Unit, 18 * Unit, Gold, 1 );
	}

	/// <summary>Fill the screen with a picture that is meant for one of 4 by 3.</summary>
	static void Cover( Painter hud, string name )
	{
		float wide = MathF.Max( Screen.Width, Screen.Height * 4 / 3f ), high = wide * 3 / 4;
		Picture( hud, name, new Rect( (Screen.Width - wide) / 2, (Screen.Height - high) / 2, wide, high ), Color.White );
	}

	void DrawLobby()
	{
		if ( !IsInLobby || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		HideSandbox( true );
		using var hud = Scene.Camera.BeginHud();
		float unit = Unit, left = LobbyX( LobbyLeft );
		var shown = _lobbyPage == LobbyPage.Maps && LobbyMaps.ElementAtOrDefault( _lobbyChoice ) is { } pointed ? pointed : LobbyKind( LobbyMap );
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black );
		if ( _lobbyPage == LobbyPage.Maps ) Cover( hud, shown.Picture );
		else
		{
			// Two pictures on top of each other, as wide as the screen and cut off below
			float wide = MathF.Max( Screen.Width, 640 * unit ), high = wide * 3 / 4;
			Picture( hud, "ui_mp/assets/main_back_top_mp", new Rect( (Screen.Width - wide) / 2, 0, wide, high * 2 / 3 ), Color.White );
			Picture( hud, "ui_mp/assets/main_back_bottom_mp", new Rect( (Screen.Width - wide) / 2, high * 2 / 3, wide, high / 3 ), Color.White );
			Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.45f ) );
		}
		Shade( hud, new Rect( LobbyX( LobbyLeft - 20 ), 0, (LobbyWide + 24) * unit, Screen.Height ), Color.Black.WithAlpha( 0.68f ) );

		_lobby.Person = PersonInLobby();
		if ( _lobbyPage != LobbyPage.Maps && SoldierSystem.Looks && _lobby.View is { IsValid: true } person ) hud.Texture( person, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White );

		Write( hud, mount, "Call of Duty", left, 34 * unit, 30 * unit, Color.White, 0 );
		Write( hud, mount, _lobbyPage switch { LobbyPage.Maps => "Map", LobbyPage.Modes => "Game Type", LobbyPage.Options => "Game Options", LobbyPage.People => "Player Model", _ => "Multiplayer Lobby" }, left, 64 * unit, 18 * unit, Gold, 0 );

		var choices = LobbyChoices;
		float size = (_lobbyPage is LobbyPage.Main or LobbyPage.Options or LobbyPage.Modes ? 17 : LobbyStep < 15 ? 12 : 14) * unit;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = LobbyPlaceOf( i );
			bool chosen = i == _lobbyChoice;
			if ( chosen ) Shade( hud, place, Color.White.WithAlpha( 0.1f ) );
			Write( hud, mount, choices[i].Text, left, place.Center.y, size, !choices[i].Works ? Grey.WithAlpha( 0.35f ) : chosen ? Gold : Color.White.WithAlpha( 0.9f ), 0 );
			if ( choices[i].Value is { } value ) Write( hud, mount, Fit( mount, value, MathF.Min( size, 13 * unit ), 170 * unit ), place.Right - 8 * unit, place.Center.y, MathF.Min( size, 13 * unit ) * (_lobbyPage == LobbyPage.Maps && value != "*" ? 0.8f : 1), choices[i].Works ? Grey : Grey.WithAlpha( 0.35f ), 1 );
		}
		if ( _lobbyPage is LobbyPage.Main or LobbyPage.Options or LobbyPage.Modes && choices.ElementAtOrDefault( _lobbyChoice )?.About is { Length: > 0 } about )
			Paragraph( hud, mount, about, left, (LobbyTop + choices.Length * LobbyStep + 18) * unit, (LobbyWide - 16) * unit, 13 * unit, Grey );
		if ( _lobbyPage != LobbyPage.Maps ) DrawParty( hud, mount, shown );
		else Write( hud, mount, shown.Title, LobbyX( LobbyEdge ), 450 * unit, 30 * unit, Color.White, 1 );
		Write( hud, mount, _lobbyPage == LobbyPage.Main ? "Esc  Leave" : "Esc  Back", left, 462 * unit, 13 * unit, Grey, 0 );
		DrawCredit( hud, mount, 240 );
		if ( LobbyCount >= 0 ) Write( hud, mount, $"Match begins in {LobbyCount}", LobbyX( LobbyEdge ), 34 * unit, 20 * unit, Gold, 1 );
		else if ( !Networking.IsHost ) Write( hud, mount, LobbyOpen ? "Waiting for the host" : "The host isn't in the lobby", LobbyX( LobbyEdge ), 34 * unit, 15 * unit, Grey, 1 );
	}

	/// <summary>Who the lobby shows: whoever is pointed at, or what the player will probably be.</summary>
	SoldierKind PersonInLobby()
	{
		if ( Mount is not { } mount ) return null;
		int wish = _lobbyPage == LobbyPage.People ? _lobbyChoice : MyLook;
		return SortOf( wish )?[0] ?? (_mapSoldiersOf == (LobbyMap, MyTeam) ? _mapSoldier : Find());

		SoldierKind Find()
		{
			_mapSoldiersOf = (LobbyMap, MyTeam);
			return _mapSoldier = MapFacts.Read( mount, LobbyKind( LobbyMap ) ).SoldiersOf( mount, MyTeam == 2 ? Team.Axis : Team.Allies ).FirstOrDefault();
		}
	}

	(string, int) _mapSoldiersOf;
	SoldierKind _mapSoldier;

	/// <summary>Everyone who's here with whether they're ready, and the map that was picked.</summary>
	void DrawParty( Painter hud, GameMount mount, MapKind map )
	{
		var everyone = Connection.All.OrderByDescending( x => x.IsHost ).ThenBy( x => x.ConnectionTime ).ToArray();
		float unit = Unit, left = LobbyX( 470 ), wide = 162 * unit, y = 222 * unit, high = 18 * unit;
		Write( hud, mount, $"Players  {everyone.Length}/{Math.Max( everyone.Length, Networking.MaxPlayers )}", left, y, 13 * unit, Grey, 0 );
		y += 12 * unit;
		foreach ( var someone in everyone.Take( MostShown ) )
		{
			var row = new Rect( left, y, wide, high );
			Shade( hud, row, Color.Black.WithAlpha( 0.6f ) );
			Shade( hud, new Rect( row.Left, row.Top, 3 * unit, high ), IsReadyIn( this, someone ) ? AlliesColor : AxisColor );
			Write( hud, mount, Fit( mount, someone.DisplayName, 13 * unit, wide * 0.68f ), left + 9 * unit, row.Center.y, 13 * unit, someone == Connection.Local ? Gold : Color.White, 0 );
			if ( someone.IsHost ) Write( hud, mount, "Host", row.Right - 6 * unit, row.Center.y, 12 * unit, Grey, 1 );
			y += high + 2 * unit;
		}
		if ( everyone.Length > MostShown ) Write( hud, mount, $"and {everyone.Length - MostShown} more", left + 9 * unit, y + 8 * unit, 12 * unit, Grey, 0 );
		else if ( BotCount > 0 ) Write( hud, mount, $"and {BotCount} bots ({BotSkill})", left + 9 * unit, y + 8 * unit, 12 * unit, Grey, 0 );

		float tall = wide * 3 / 4, top = 445 * unit - tall;
		Shade( hud, new Rect( left - unit, top - unit, wide + 2 * unit, tall + 2 * unit ), Grey.WithAlpha( 0.6f ) );
		Picture( hud, map.Picture, new Rect( left, top, wide, tall ), Color.White );
		Shade( hud, new Rect( left, top + tall - 32 * unit, wide, 32 * unit ), Color.Black.WithAlpha( 0.7f ) );
		Write( hud, mount, map.Title, left + 7 * unit, top + tall - 22 * unit, 16 * unit, Color.White, 0 );
		Write( hud, mount, ModeTitle( LobbyMode ), left + 7 * unit, top + tall - 8 * unit, 11 * unit, Gold, 0 );
	}

	static void Paragraph( Painter hud, GameMount mount, string text, float x, float y, float wide, float size, Color color )
	{
		var line = "";
		foreach ( var word in text.Split( ' ' ) )
		{
			var longer = line == "" ? word : $"{line} {word}";
			if ( line != "" && Measure( mount, longer, size ) > wide )
			{
				Write( hud, mount, line, x, y, size, color, 0 );
				y += size * 1.1f;
				longer = word;
			}
			line = longer;
		}
		Write( hud, mount, line, x, y, size, color, 0 );
	}
}

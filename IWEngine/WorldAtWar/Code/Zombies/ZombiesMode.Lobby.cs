namespace WorldAtWar;

public enum LobbyKey { F1, F2, F4, F6, F10 }

// The co-op lobby of the original, where everyone gets together, the host picks a map and starts
public sealed partial class ZombiesMode
{
	enum LobbyPage { Main, Maps, Options, People }
	sealed record LobbyChoice( string Text, string About, Action Pick, string Value = null, bool Works = true );

	[Title( "Lobby Key" ), Group( "World at War" ), Order( -11 )]
	[ConVar( "waw.lobby_key", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The key that opens the zombies lobby, where the host picks the map and starts the game for everyone. In the editor, F10 always does too." )]
	public static LobbyKey OpensLobby { get; set; } = LobbyKey.F6;

	[Title( "Magic" ), Group( "World at War" ), Order( -6 )]
	[ConVar( "waw.magic", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, have perk machines, the Pack-a-Punch, the mystery box and power-ups. Without it, they don't do anything and there are only the guns on the walls." )]
	public static bool HasMagic { get; set; } = true;

	[Title( "Headshots Only" ), Group( "World at War" ), Order( -6 )]
	[ConVar( "waw.headshots_only", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, only hits to the head and explosions hurt zombies." )]
	public static bool HeadshotsOnly { get; set; }

	const string StartScene = "scenes/sandbox.scene", FirstMap = "nacht_der_untoten", LobbySong = "mx_zombie_splash_screen", MoveSound = "mouse_over", PickSound = "mouse_click", CountSound = "match_countdown_tick";
	const string LobbyBack = "menu_background_coop", LobbyEmblem = "playlist_coop_zombie", LobbyRowBack = "menu_button_backing_highlight", LobbyStrip = "lobby_strip_whole";
	const int LobbyWait = 5, LobbyRows = 8;
	/// <summary>How long those who are done wait for everyone else to have the map.</summary>
	const float LongestLoad = 90;
	const float SettleTime = 4;
	const float LobbyLeft = 80, LobbyTop = 150, LobbyStep = 36, LobbyWidth = 380, LobbyRight = 760, LobbyEdge = 1200;
	static int[] StartRounds => [1, 5, 10, 15, 20];
	static Color MenuGrey => new( 0.69f, 0.69f, 0.69f );
	static Color MenuGold => new( 0.95f, 0.72f, 0.21f );

	/// <summary>What the lobby is painted with, by the names of the game's pictures.</summary>
	internal static string[] LobbyPictures => [LobbyBack, LobbyEmblem, LobbyRowBack, LobbyStrip, "menu_lobby_ready", "menu_lobby_not_ready", .. MapKind.All.Select( x => x.LoadPicture )];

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
	/// <summary>The one that the host was told about.</summary>
	MapFiller _ownMap;
	RealTimeSince _sinceOwnMap = 0, _sinceOff = 0;
	readonly Game.Overlay _overlay = new();
	bool _wasOpen, _agreesInLobby = true, _leaving, _hidesForMap;
	RealTimeUntil _lobbyStep;
	/// <summary>How fast time went before the lobby stopped it.</summary>
	float? _speed;

	LobbyScreen _lobby;
	LobbyPage _lobbyPage;
	int _lobbyChoice, _lobbyWay;
	Vector2 _lobbyMouse;
	SoundHandle _lobbySong;

	bool IsInLobby => _lobby.IsValid();
	static bool IsAlone => Networking.IsHost && Connection.All.Count <= 1;
	static Guid MyId => Connection.Local?.Id ?? Guid.Empty;
	static bool IsReadyIn( ZombiesMode mode, Connection someone ) => someone.IsHost || mode.LobbyReady.GetValueOrDefault( someone.Id );
	/// <summary>The game's own text in the player's language.</summary>
	static string Words( string name, string otherwise = "" ) => Mount?.TextOf( name ) is { Length: > 0 } text ? text : otherwise;
	static MapKind LobbyKind( string map ) => MapKind.Find( map ) ?? MapKind.All[0];

	[ConCmd( "waw.lobby", Help = "Open or close the zombies lobby." )]
	public static void ToggleLobby()
	{
		if ( Current is not { } mode ) return;
		if ( mode.IsInLobby ) mode.LeaveLobby();
		else OpenLobby();
	}

	/// <summary>A button in the pause menu, as keys can be taken by something else. Every one of these mounts has its own there.</summary>
	[PauseAction( "World at War Zombies Lobby", Icon = "groups", Order = 13, DismissOnPress = true, Tooltip = "Pick a map and the rules, and start the game for everyone." )]
	public static void OpenLobby() => _ = OpenLobbyAsync();

	static async Task OpenLobbyAsync()
	{
		if ( await GameMount.ReadyAsync() is null ) Mount?.LogWarning( "World at War Zombies Lobby: the game wasn't found on this computer" );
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
		_lobbySong = mount.Sounds?.StartFlat( LobbySong );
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

	/// <summary>A game that's going on stands still for someone who's alone, until somebody joins.</summary>
	void KeepTime()
	{
		bool stops = (IsMenuOpen || IsInLobby) && Phase != RoundPhase.Off && IsAlone;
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
		MoveInLobby();
		if ( IsInLobby ) Input.Suppressed = true;
	}

	void GoBackInLobby()
	{
		Mount?.Sounds?.PlayFlat( PickSound );
		if ( Networking.IsHost && LobbyCount >= 0 ) LobbyCount = -1;
		else if ( _lobbyPage == LobbyPage.Main ) LeaveLobby();
		else Show( LobbyPage.Main, _lobbyPage switch { LobbyPage.Maps => 1, LobbyPage.People => CharacterChoice, _ => 2 } );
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
	static float LobbyUnit => MathF.Min( Screen.Height / ScreenHeight, Screen.Width / 1280f );
	static float LobbyX( float x ) => Screen.Width / 2 + (x - 640) * LobbyUnit;
	static Rect LobbyPlaceOf( int choice ) => new( LobbyX( LobbyLeft - 14 ), (LobbyTop + choice * LobbyStep) * LobbyUnit, LobbyWidth * LobbyUnit, LobbyStep * LobbyUnit );

	int? LobbyUnder( Vector2 mouse )
	{
		int count = LobbyChoices.Length;
		for ( int i = 0; i < count; i++ ) if ( LobbyPlaceOf( i ).IsInside( mouse ) ) return i;
		return null;
	}

	/// <summary>The maps that this installation has.</summary>
	static MapKind[] LobbyMaps => MapKind.All.Where( x => Mount?.HasZone( x.Zone ) == true ).ToArray();
	static string YesOrNo( bool yes ) => yes ? "On" : "Off";
	static string GameOrOwn( bool game ) => game ? "World at War" : "s&box";

	LobbyChoice[] LobbyChoices => _lobbyPage switch
	{
		LobbyPage.Main when Networking.IsHost =>
		[
			LobbyCount < 0 ? new( Words( "MENU_START_GAME", "Start Game" ), "Take everyone to the map and start with the first round.", () => (LobbyCount, _lobbyStep) = (LobbyWait, 1) ) : new( "Cancel", "", () => LobbyCount = -1 ),
			new( Words( "MENU_SELECT_LEVEL", "Select Level" ), "Pick one of the four maps.", () => Show( LobbyPage.Maps, Math.Max( 0, Array.FindIndex( LobbyMaps, x => x.Id == LobbyMap ) ) ), LobbyKind( LobbyMap ).Title, LobbyCount < 0 ),
			new( Words( "MENU_GAME_OPTIONS", "Game Options..." ), "Change the rules for everyone.", () => Show( LobbyPage.Options ), null, LobbyCount < 0 ),
			.. Shared
		],
		LobbyPage.Main => [new( LobbyReady.GetValueOrDefault( MyId ) ? "Not Ready" : "Ready", "Let the host know that you're ready.", () => Register( !LobbyReady.GetValueOrDefault( MyId ) ) ), .. Shared],
		LobbyPage.Maps => LobbyMaps.Select( x => new LobbyChoice( x.Title, "", () => PickMap( x ), x.Id == LobbyMap ? "*" : null ) ).ToArray(),
		LobbyPage.Options when Networking.IsHost =>
		[
			new( "Starting Round", "The round that the game starts with.", () => FirstRound = StartRounds.FirstOrDefault( x => x > FirstRound, 1 ), FirstRound.ToString() ),
			new( "Magic", "Perk machines, the Pack-a-Punch, the mystery box and power-ups. Turn it off to have only the guns on the walls.", () => HasMagic = !HasMagic, YesOrNo( HasMagic ) ),
			new( "Headshots Only", "Only hits to the head and explosions hurt zombies.", () => HeadshotsOnly = !HeadshotsOnly, YesOrNo( HeadshotsOnly ) ),
			new( "Solo Self-Revive", "When you play alone, Quick Revive gets you back up by itself, up to three times. Turn it off to have going down end the game, like in the original.", () => SelfRevive = !SelfRevive, YesOrNo( SelfRevive ) ),
			new( "Nacht Perks", "Nacht der Untoten had no perk machines. This puts the four of the other maps into it, and the Pack-a-Punch if you like.", () => NachtPerks = NachtPerks switch { AddedMachines.Off => AddedMachines.Perks, AddedMachines.Perks => AddedMachines.PerksAndPack, _ => AddedMachines.Off }, NachtPerks switch { AddedMachines.Perks => "Perks", AddedMachines.PerksAndPack => "With Pack-a-Punch", _ => "Off" } ),
			new( "Gun Limit", "Two guns, a knife and grenades, like in the original. Turn it off to keep the Sandbox weapons.", () => ClassicRules = !ClassicRules, YesOrNo( ClassicRules ) ),
			new( "Movement", "World at War has its own speeds, a sprint that runs out and lying down. s&box moves like Sandbox does.", () => SprintSystem.InZombies = !SprintSystem.InZombies, GameOrOwn( SprintSystem.InZombies ) ),
			new( "Player Models", "World at War shows everyone as the character they picked, with the original animations. s&box shows their own avatars.", () => SurvivorSystem.Enabled = !SurvivorSystem.Enabled, GameOrOwn( SurvivorSystem.Enabled ) ),
			new( Words( "MENU_BACK", "Back" ), "", () => Show( LobbyPage.Main, 2 ) )
		],
		LobbyPage.People => LobbyPeople.Select( PersonRow ).ToArray(),
		_ => [new( Words( "MENU_BACK", "Back" ), "", () => Show( LobbyPage.Main ) )]
	};

	LobbyChoice[] Shared =>
	[
		CharacterRow,
		new( Words( "MENU_INVITE_FRIENDS", "Invite Friends" ), "Your friends join this lobby, and come along when the game starts.", Invite ),
		new( "Leave Lobby", Networking.IsHost ? "Close the lobby for everyone and go back to Sandbox." : $"Go back to Sandbox. {OpensLobby} opens the lobby again.", LeaveLobby )
	];

	static void Invite() => Game.Overlay.ShowFriendsList( new Sandbox.Modals.FriendsListModalOptions { ShowOnlineMembers = true, ShowOfflineMembers = false } );

	void PickMap( MapKind map )
	{
		if ( Networking.IsHost ) LobbyMap = map.Id;
		Show( LobbyPage.Main, 1 );
	}

	/// <summary>Everyone says whether they're ready.</summary>
	[Rpc.Host]
	static void Register( bool ready )
	{
		if ( Current is { LobbyOpen: true } mode ) mode.LobbyReady[Rpc.Caller?.Id ?? MyId] = ready;
	}

	void CountDown()
	{
		if ( !LobbyOpen || LobbyCount < 0 || !_lobbyStep ) return;
		_lobbyStep = 1;
		if ( --LobbyCount >= 0 ) Tick();
		else StartLobby();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Tick()
	{
		if ( Current is { IsInLobby: true } ) Mount?.Sounds?.PlayFlat( CountSound );
	}

	/// <summary>Take everyone to the map that was picked. The scene starts anew, the same way as when Sandbox is started on it.</summary>
	async void StartLobby()
	{
		if ( MapKind.Find( LobbyMap ) is not { } kind || _leaving ) return;
		bool same = Scene.GetAllComponents<MapFiller>().Any( x => x.Map == kind.Id && x.IsFilled );
		LeaveLobby();
		if ( same )
		{
			if ( Enabled && Phase != RoundPhase.Off ) StartOver();
			Enabled = true;
			return;
		}
		if ( Phase != RoundPhase.Off ) Stop();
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

	/// <summary>Everything from the first round again, on the host.</summary>
	void StartOver()
	{
		if ( IsMenuOpen ) CloseMenu();
		if ( !Networking.IsHost ) return;
		if ( Alive( Scene ).Any() )
		{
			foreach ( var player in Alive( Scene ) ) PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
			Begin();
			return;
		}
		// Starts as soon as there's someone to play
		ClearHorde();
		Phase = RoundPhase.Over;
		_wait = 0;
	}

	/// <summary>Let the host know once this computer has all of the map.</summary>
	void SayArrived()
	{
		// The rounds are off again after the way here
		if ( _fromLobby && Networking.IsHost && !_leaving && Map is not null )
		{
			if ( !Enabled ) Enabled = true;
			if ( Phase == RoundPhase.Off ) _sinceOff = 0;
			else if ( _sinceOff > SettleTime ) _fromLobby = false;
		}
		if ( Map is not { IsFilled: true } map || map == _ownMap || !Me.IsValid() ) return;
		_ownMap = map;
		_sinceOwnMap = 0;
		Arrive();
	}

	[Rpc.Host]
	static void Arrive() => Current?._arrived.Add( Rpc.Caller?.Id ?? MyId );

	/// <summary>Whether nobody is still loading. The game starts without those who take very long.</summary>
	bool IsEveryoneHere => !_fromLobby || Map is not null && _ownMap == Map && (_sinceOwnMap > LongestLoad || Connection.All.All( x => _arrived.Contains( x.Id ) ));

	/// <summary>The game's own picture for a map that isn't there yet.</summary>
	void DrawLoading()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !ClassicHud || !Scene.Camera.IsValid() || Mount is not { IsMounted: true } mount ) return;
		var filler = Scene.GetAllComponents<MapFiller>().FirstOrDefault( x => !x.IsFilled );
		bool waits = filler is null && Networking.IsHost && _fromLobby && Phase == RoundPhase.Off && Map is not null;
		if ( filler is null && !waits )
		{
			if ( _hidesForMap && Phase == RoundPhase.Off ) HideSandbox( false );
			_hidesForMap = false;
			return;
		}
		if ( MapKind.Find( (filler ?? Map).Map ) is not { } kind ) return;
		_hidesForMap = true;
		HideSandbox( true );
		using var hud = Scene.Camera.BeginHud();
		float unit = LobbyUnit;
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black );
		Cover( hud, mount, kind.LoadPicture, Color.White );
		Shade( hud, new Rect( 0, Screen.Height - 84 * unit, Screen.Width, 84 * unit ), Color.Black.WithAlpha( 0.6f ) );
		Write( hud, mount, kind.Title, LobbyX( LobbyLeft ), Screen.Height - 42 * unit, 44 * unit, Color.White, 0 );
		Write( hud, mount, (waits ? "Waiting for other players" : "Loading") + new string( '.', 1 + (int)(RealTime.Now * 2) % 3 ), LobbyX( LobbyRight + 170 ), Screen.Height - 42 * unit, 26 * unit, MenuGold, 0 );
	}

	/// <summary>Fill the screen with a picture that is meant for wide ones.</summary>
	static void Cover( Painter hud, GameMount mount, string name, Color tint )
	{
		float wide = MathF.Max( Screen.Width, Screen.Height * 16 / 9f ), high = wide * 9 / 16;
		Picture( hud, mount, name, new Rect( (Screen.Width - wide) / 2, (Screen.Height - high) / 2, wide, high ), tint );
	}

	void DrawLobby()
	{
		if ( !IsInLobby || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		HideSandbox( true );
		using var hud = Scene.Camera.BeginHud();
		float unit = LobbyUnit, left = LobbyX( LobbyLeft );
		var shown = _lobbyPage == LobbyPage.Maps && LobbyMaps.ElementAtOrDefault( _lobbyChoice ) is { } pointed ? pointed : LobbyKind( LobbyMap );
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black );
		// A map fills the screen while it's being picked
		Cover( hud, mount, _lobbyPage == LobbyPage.Maps ? shown.LoadPicture : LobbyBack, Color.White );
		if ( _lobbyPage == LobbyPage.Maps ) Shade( hud, new Rect( 0, 0, LobbyX( LobbyLeft + LobbyWidth + 30 ), Screen.Height ), Color.Black.WithAlpha( 0.88f ) );

		_lobby.Person = PersonInLobby();
		if ( _lobbyPage != LobbyPage.Maps && SurvivorSystem.Enabled && _lobby.View is { IsValid: true } person ) hud.Texture( person, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White );

		Picture( hud, mount, LobbyEmblem, new Rect( left - 16 * unit, 26 * unit, 104 * unit, 104 * unit ), Color.White );
		Write( hud, mount, Words( "MENU_NAZI_ZOMBIES", "Nazi Zombies" ), left + 100 * unit, 62 * unit, 42 * unit, Color.White, 0 );
		Write( hud, mount, _lobbyPage switch { LobbyPage.Maps => Words( "MENU_SELECT_LEVEL", "Select Level" ), LobbyPage.Options => "Game Options", LobbyPage.People => "Character", _ => Words( "MENU_LOBBY", "Lobby" ) }, left + 100 * unit, 98 * unit, 27 * unit, MenuGold, 0 );

		var choices = LobbyChoices;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = LobbyPlaceOf( i );
			bool chosen = i == _lobbyChoice;
			if ( chosen ) Picture( hud, mount, LobbyRowBack, place, Color.White.WithAlpha( 0.3f ) );
			Write( hud, mount, choices[i].Text, left, place.Center.y, 28 * unit, !choices[i].Works ? MenuGrey.WithAlpha( 0.35f ) : chosen ? Color.White : MenuGrey, 0 );
			if ( choices[i].Value is { } value ) Write( hud, mount, value, place.Right - 12 * unit, place.Center.y, 23 * unit, choices[i].Works ? MenuGold : MenuGold.WithAlpha( 0.35f ), 1 );
		}
		float y = (LobbyTop + choices.Length * LobbyStep + 14) * unit;
		string about = _lobbyPage == LobbyPage.Maps ? AboutOf( shown ) : choices.ElementAtOrDefault( _lobbyChoice )?.About;
		if ( about is { Length: > 0 } )
		{
			Shade( hud, new Rect( left, y, (LobbyWidth - 28) * unit, MathF.Max( 1, unit ) ), MenuGrey.WithAlpha( 0.4f ) );
			Paragraph( hud, mount, about, left, y + 20 * unit, (LobbyWidth - 28) * unit, 21 * unit, MenuGrey );
		}

		if ( _lobbyPage != LobbyPage.Maps )
		{
			DrawParty( hud, mount, unit );
			DrawCard( hud, mount, shown, unit );
		}
		Write( hud, mount, "ESC", left, Screen.Height - 34 * unit, 22 * unit, MenuGold, 0 );
		Write( hud, mount, _lobbyPage == LobbyPage.Main ? "Leave" : Words( "MENU_BACK", "Back" ), left + 50 * unit, Screen.Height - 34 * unit, 22 * unit, MenuGrey, 0 );
		if ( LobbyCount >= 0 ) Write( hud, mount, $"{Words( "MENU_MATCH_BEGINNING_IN", "Match Begins in:" )} {LobbyCount}", LobbyX( LobbyEdge ), 84 * unit, 32 * unit, MenuGold, 1 );
		else if ( !Networking.IsHost ) Write( hud, mount, LobbyOpen ? Words( "MENU_WAITING_FOR_HOST", "Waiting for the host" ) : "The host isn't in the lobby", LobbyX( LobbyEdge ), 84 * unit, 24 * unit, MenuGrey, 1 );
	}

	static string AboutOf( MapKind map ) => Words( map.About, Words( "MENU_ZOMBIE_MODE_DESC", "Fight for the survival of your team against the horde of undead." ) );

	/// <summary>Everyone who's here, and whether they're ready.</summary>
	void DrawParty( Painter hud, GameMount mount, float unit )
	{
		var everyone = Connection.All.OrderByDescending( x => x.IsHost ).ThenBy( x => x.ConnectionTime ).ToArray();
		float left = LobbyX( LobbyRight ), wide = (LobbyEdge - LobbyRight) * unit, y = 114 * unit, high = 32 * unit;
		Write( hud, mount, Words( "MENU_PLAYERS", "Players" ), left + 12 * unit, y, 22 * unit, MenuGrey, 0 );
		Write( hud, mount, $"{everyone.Length}/{Math.Max( everyone.Length, Networking.MaxPlayers )}", left + wide - 12 * unit, y, 22 * unit, MenuGrey, 1 );
		y += 18 * unit;
		for ( int i = 0; i < LobbyRows; i++ )
		{
			// Empty places are there too, like in the original
			var someone = everyone.ElementAtOrDefault( i );
			if ( someone is null && i >= Networking.MaxPlayers && i >= 4 ) break;
			var row = new Rect( left, y, wide, high );
			bool mine = someone is not null && someone == Connection.Local;
			Shade( hud, row, Color.Black.WithAlpha( someone is null ? 0.25f : 0.5f ) );
			Picture( hud, mount, LobbyStrip, row, Color.White.WithAlpha( mine ? 0.35f : someone is null ? 0.06f : 0.16f ) );
			if ( someone is not null )
			{
				Picture( hud, mount, IsReadyIn( this, someone ) ? "menu_lobby_ready" : "menu_lobby_not_ready", new Rect( left + 10 * unit, row.Center.y - 9 * unit, 18 * unit, 18 * unit ), Color.White );
				Write( hud, mount, Fit( mount, someone.DisplayName, 24 * unit, wide * 0.68f ), left + 40 * unit, row.Center.y, 24 * unit, PlayerColors[i % PlayerColors.Length], 0 );
				if ( SurvivorSystem.Enabled && WishOf( someone.Id ) != Survivor.Original ) Write( hud, mount, CharacterTitle( someone.Id ), row.Right - (someone.IsHost ? 64 : 14) * unit, row.Center.y, 20 * unit, MenuGrey, 1 );
				if ( someone.IsHost ) Write( hud, mount, "Host", row.Right - 14 * unit, row.Center.y, 20 * unit, MenuGold, 1 );
			}
			y += high + 3 * unit;
		}
		if ( everyone.Length > LobbyRows ) Write( hud, mount, $"and {everyone.Length - LobbyRows} more", left + 14 * unit, y + 10 * unit, 18 * unit, MenuGrey, 0 );
	}

	/// <summary>The map that was picked, and how it's played.</summary>
	static void DrawCard( Painter hud, GameMount mount, MapKind map, float unit )
	{
		float wide = (LobbyEdge - LobbyRight) * unit, high = wide * 9 / 16, left = LobbyX( LobbyRight ), top = Screen.Height - 34 * unit - high;
		Shade( hud, new Rect( left - 2 * unit, top - 2 * unit, wide + 4 * unit, high + 4 * unit ), MenuGrey.WithAlpha( 0.5f ) );
		Picture( hud, mount, map.LoadPicture, new Rect( left, top, wide, high ), Color.White );
		Shade( hud, new Rect( left, top + high - 40 * unit, wide, 40 * unit ), Color.Black.WithAlpha( 0.75f ) );
		Write( hud, mount, map.Title, left + 14 * unit, top + high - 20 * unit, 28 * unit, Color.White, 0 );
		Write( hud, mount, $"Round {FirstRound}", left + wide - 14 * unit, top + high - 20 * unit, 22 * unit, MenuGold, 1 );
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

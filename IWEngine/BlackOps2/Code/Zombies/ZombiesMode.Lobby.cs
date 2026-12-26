namespace BlackOps2;

// The menu of the original where everyone gets together, picks a map and who they are, and starts
public sealed partial class ZombiesMode
{
	enum LobbyPage { Main, Regions, Places, Options, People }
	sealed record LobbyChoice( string Text, string About, Action Pick, string Value = null, bool Works = true, Action Shown = null );

	[Title( "Lobby Key" ), Group( "Black Ops II" ), Order( -11 )]
	[ConVar( "bo2.lobby_key", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The key that opens the zombies lobby, where the host picks the map and everyone picks their character." )]
	public static DebugKey OpensLobby { get; set; } = DebugKey.F4;

	[Title( "Magic" ), Group( "Black Ops II" ), Order( -6 )]
	[ConVar( "bo2.magic", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, have perk machines, the Pack-a-Punch, the mystery box and power-ups. Without it, there are only the guns on the walls." )]
	public static bool HasMagic { get; set; } = true;

	[Title( "Headshots Only" ), Group( "Black Ops II" ), Order( -6 )]
	[ConVar( "bo2.headshots_only", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, only hits to the head and explosions hurt zombies." )]
	public static bool HeadshotsOnly { get; set; }

	const string StartScene = "scenes/sandbox.scene", FirstMap = "zm_transit", LobbySong = "mus_zombie_splash_screen";
	const int LobbyWait = 5, LobbyRows = 8;
	/// <summary>How long those who are done wait for everyone else to have the map.</summary>
	const float LongestLoad = 90;
	const float SettleTime = 4;
	const float LobbyLeft = 76, LobbyTop = 176, LobbyStep = 36, LobbyWidth = 330, LobbyRight = 880, LobbyEdge = 1204, PeopleStep = 27;
	static int[] StartRounds => [1, 5, 10, 15, 20];

	/// <summary>The host has it open, so everyone is in it.</summary>
	[Sync( SyncFlags.FromHost )] bool LobbyOpen { get; set; }
	[Sync( SyncFlags.FromHost )] string LobbyMap { get; set; } = FirstMap;
	/// <summary>Seconds until it starts, or below zero.</summary>
	[Sync( SyncFlags.FromHost )] int LobbyCount { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> LobbyPeople { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, bool> LobbyReady { get; set; } = new();

	/// <summary>Goes along to the next map, on the host.</summary>
	static bool _fromLobby;
	/// <summary>Who has the whole map by now.</summary>
	readonly HashSet<Guid> _arrived = [];
	/// <summary>The one that the host was told about.</summary>
	MapFiller _ownMap;
	RealTimeSince _sinceOwnMap = 0, _sinceOff = 0;
	bool _wasOpen, _agreesInLobby = true, _leaving;
	RealTimeUntil _lobbyStep;

	LobbyScreen _lobby;
	LobbyPage _lobbyPage;
	int _lobbyChoice, _lobbyWay;
	string _region;
	Vector2 _lobbyMouse;
	SoundHandle _lobbySong, _loadSong;
	RealTimeSince _sinceTold = 100;

	bool IsInLobby => _lobby.IsValid();
	static string Words( string name ) => Mount?.TextOf( name ) ?? "";
	static Guid MyId => Connection.Local?.Id ?? Guid.Empty;
	static bool IsReadyIn( ZombiesMode mode, Connection someone ) => someone.IsHost || mode.LobbyReady.GetValueOrDefault( someone.Id );

	static string TitleOf( Soldier soldier ) => DisplayInfo.ForEnumValues( typeof( Soldier ) ).FirstOrDefault( x => x.ClassName == soldier.ToString() || x.Name == soldier.ToString() ).Name ?? soldier.ToString();
	static Soldier MyWish => Enum.TryParse( MovementSystem.MyCharacter, true, out Soldier own ) && Enum.IsDefined( own ) ? own : MovementSystem.Character;

	[ConCmd( "bo2.lobby", Help = "Open or close the zombies lobby." )]
	public static void ToggleLobby()
	{
		if ( Current is not { } mode ) return;
		if ( mode.IsInLobby ) mode.LeaveLobby();
		else OpenLobby();
	}

	/// <summary>A button in the pause menu, as keys can be taken by something else. Every one of these mounts has its own there.</summary>
	[PauseAction( "Black Ops II Zombies Lobby", Icon = "groups", Order = 14, DismissOnPress = true, Tooltip = "Pick a map and the rules, and start the game for everyone." )]
	public static void OpenLobby() => _ = OpenLobbyAsync();

	static async Task OpenLobbyAsync()
	{
		if ( await GameMount.ReadyAsync() is null ) Mount?.LogWarning( "Black Ops II Zombies Lobby: the game wasn't found on this computer" );
		else if ( Current is { IsInLobby: false } own && (Networking.IsHost || own.LobbyOpen) ) own.EnterLobby();
	}

	void EnterLobby()
	{
		if ( IsInLobby || Mount is not { IsMounted: true } mount || Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( IsMenuOpen ) CloseMenu();
		if ( _debugOpen ) CloseDebug();
		if ( Networking.IsHost )
		{
			LobbyMap = Scene.GetAllComponents<MapFiller>().FirstOrDefault()?.Map ?? LobbyMap;
			LobbyReady.Clear();
			LobbyCount = -1;
			LobbyOpen = _wasOpen = true;
		}
		_lobby = LobbyScreen.Open( Scene );
		_sinceTold = 100;
		_leaving = false;
		Show( LobbyPage.Main );
		_lobbySong = mount.Sounds?.StartFlat( LobbySong );
	}

	/// <summary>The host takes everyone along.</summary>
	void LeaveLobby()
	{
		if ( Networking.IsHost ) (LobbyOpen, _wasOpen, LobbyCount) = (false, false, -1);
		else if ( LobbyReady.GetValueOrDefault( MyId ) ) TellLobby( LobbyPeople.GetValueOrDefault( MyId ) ?? "", false );
		if ( _lobby.IsValid() ) _lobby.GameObject.Destroy();
		_lobby = null;
		_lobbySong?.Stop( 0.5f );
		_lobbySong = null;
		Input.Suppressed = false;
		HideSandbox( false );
		KeepTime();
	}

	void Show( LobbyPage page, int choice = 0 )
	{
		_lobbyPage = page;
		_lobbyChoice = choice;
		_agreesInLobby = true;
		_lobbyMouse = Mouse.Position;
		LobbyChoices.ElementAtOrDefault( choice )?.Shown?.Invoke();
	}

	/// <summary>Goes before the other menus.</summary>
	void ReadLobby()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		SayArrived();
		if ( _overlay.IsOpen || _overlay.IsPauseMenuOpen ) return;
		if ( Input.Keyboard.Pressed( OpensLobby.ToString() ) ) ToggleLobby();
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
		if ( _sinceTold > 3 ) TellLobby( MyWish.ToString(), LobbyReady.GetValueOrDefault( MyId ) );
		MoveInLobby();
		var choices = LobbyChoices;
		_lobby.Person = _lobbyPage == LobbyPage.People && _lobbyChoice < People.Length ? People[_lobbyChoice] : MyWish;
		_lobby.ShowsPerson = _lobbyPage is LobbyPage.Main or LobbyPage.People;
		if ( _lobbyPage is LobbyPage.Main or LobbyPage.Options or LobbyPage.People ) _lobby.Target = LobbyPlace.Find( LobbyMap );
		Input.Suppressed = true;
	}

	void GoBackInLobby()
	{
		Mount?.Sounds?.PlayFlat( "uin_cmn_backout" );
		if ( Networking.IsHost && LobbyCount >= 0 ) LobbyCount = -1;
		else if ( _lobbyPage == LobbyPage.Main ) LeaveLobby();
		else if ( _lobbyPage == LobbyPage.Places ) ShowRegions();
		else Show( LobbyPage.Main );
	}

	void MoveInLobby()
	{
		var choices = LobbyChoices;
		int way = (Input.Down( "Backward" ) || Input.Keyboard.Down( "DOWN" ) ? 1 : 0) - (Input.Down( "Forward" ) || Input.Keyboard.Down( "UP" ) ? 1 : 0), step = way == _lobbyWay ? 0 : way;
		bool agrees = Input.Down( "Jump" ) || Input.Keyboard.Down( "ENTER" ), picks = agrees && !_agreesInLobby;
		(_lobbyWay, _agreesInLobby) = (way, agrees);
		if ( step != 0 ) PointInLobby( (_lobbyChoice + step + choices.Length) % choices.Length );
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
		LobbyChoices.ElementAtOrDefault( choice )?.Shown?.Invoke();
		Mount?.Sounds?.PlayFlat( "cac_main_nav" );
	}

	void PickInLobby()
	{
		if ( LobbyChoices.ElementAtOrDefault( _lobbyChoice ) is not { } choice ) return;
		Mount?.Sounds?.PlayFlat( choice.Works ? "uin_main_nav" : "cac_cmn_deny" );
		if ( choice.Works ) choice.Pick();
	}

	internal void ClickLobby( Vector2 mouse )
	{
		if ( !IsInLobby || LobbyUnder( mouse ) is not { } pointed ) return;
		PointInLobby( pointed );
		PickInLobby();
	}

	float LobbyRow => _lobbyPage == LobbyPage.People ? PeopleStep : LobbyStep;
	/// <summary>The lobby is as wide as the game's own screen, in the middle of wider ones.</summary>
	static float LobbyUnit => MathF.Min( Screen.Height / ScreenHeight, Screen.Width / 1280f );
	static float LobbyX( float x ) => Screen.Width / 2 + (x - 640) * LobbyUnit;
	Rect LobbyPlaceOf( int choice ) => new( LobbyX( LobbyLeft - 14 ), (LobbyTop + choice * LobbyRow) * LobbyUnit, LobbyWidth * LobbyUnit, LobbyRow * LobbyUnit );

	int? LobbyUnder( Vector2 mouse )
	{
		var choices = LobbyChoices;
		for ( int i = 0; i < choices.Length; i++ ) if ( LobbyPlaceOf( i ).IsInside( mouse ) ) return i;
		if ( _lobbyPage != LobbyPage.Regions ) return null;
		// The signs on the globe can be clicked too
		float reach = 34 * LobbyUnit;
		var regions = Regions;
		for ( int i = 0; i < regions.Length; i++ ) if ( _lobby.PointOn( regions[i] ) is { } at && at.Distance( mouse ) < reach ) return i;
		return null;
	}

	static LobbyPlace[] Here => LobbyPlace.All.Where( x => Mount is { } mount && MapKind.Find( x.Map ) is { } kind && kind.IsIn( mount ) ).ToArray();
	static LobbyPlace[] Regions => Here.GroupBy( x => x.Region ).Select( x => x.First() ).ToArray();
	static Soldier[] People => Enum.GetValues<Soldier>().Where( x => x is Soldier.Avatar or Soldier.Random || Mount is { } mount && Soldiers.ModelOf( mount, x ) is not null ).ToArray();
	static string YesOrNo( bool yes ) => yes ? "ON" : "OFF";

	void ShowRegions()
	{
		var regions = Regions;
		Show( LobbyPage.Regions, Math.Max( 0, Array.FindIndex( regions, x => x.Region == LobbyPlace.Find( LobbyMap ).Region ) ) );
	}

	LobbyChoice[] LobbyChoices => _lobbyPage switch
	{
		LobbyPage.Main when Networking.IsHost =>
		[
			LobbyCount < 0 ? new( "START GAME", Words( "ZMUI_START_MATCH_DESC" ), () => (LobbyCount, _lobbyStep) = (LobbyWait, 1) ) : new( "CANCEL", "", () => LobbyCount = -1 ),
			new( Words( "ZMUI_MAP_CAPS" ), Words( "ZMUI_MAP_SELECTION_DESC" ), ShowRegions, Words( LobbyPlace.Find( LobbyMap ).Name ), LobbyCount < 0 ),
			new( "GAME OPTIONS", Words( "ZMUI_CUSTOM_MATCH_DESC" ), () => Show( LobbyPage.Options ), null, LobbyCount < 0 ),
			.. Shared
		],
		LobbyPage.Main => [new( LobbyReady.GetValueOrDefault( MyId ) ? "NOT READY" : "READY UP", Words( "ZMUI_READYUP_DESC" ), () => TellLobby( MyWish.ToString(), !LobbyReady.GetValueOrDefault( MyId ) ) ), .. Shared],
		LobbyPage.Regions => Regions.Select( x => new LobbyChoice( Words( x.Region ), Here.Count( y => y.Region == x.Region ) > 1 ? Words( "ZMUI_TRANSIT_LOC" ) : Words( x.About ), () => PickRegion( x ), Shown: () => _lobby.Target = x ) ).ToArray(),
		LobbyPage.Places => Here.Where( x => x.Region == _region ).Select( x => new LobbyChoice( x.Name == x.Mode ? Words( x.Name ) : $"{Words( x.Mode )} - {Words( x.Name )}", Words( x.About ), () => PickPlace( x ) ) ).ToArray(),
		LobbyPage.Options =>
		[
			new( Words( "ZMUI_STARTING_ROUND_CAPS" ), Words( "ZMUI_STARTING_ROUND_DESC" ), () => FirstRound = StartRounds.FirstOrDefault( x => x > FirstRound, 1 ), FirstRound.ToString() ),
			new( Words( "ZMUI_MAGIC_CAPS" ), Words( "ZMUI_MAGIC_DESC" ), () => HasMagic = !HasMagic, YesOrNo( HasMagic ) ),
			new( Words( "ZMUI_HEADSHOTS_ONLY_CAPS" ), Words( "ZMUI_HEADSHOTS_ONLY_DESC" ), () => HeadshotsOnly = !HeadshotsOnly, YesOrNo( HeadshotsOnly ) ),
			new( "PERK LIMIT", "Four perks at once, like in the original. Off lets everyone have all of them.", () => LimitsPerks = !LimitsPerks, YesOrNo( LimitsPerks ) ),
			new( "BACK", "", () => Show( LobbyPage.Main, 2 ) )
		],
		LobbyPage.People => People.Select( x => new LobbyChoice( TitleOf( x ).ToUpperInvariant(), "", () => PickPerson( x ), x == MyWish ? "*" : null ) ).ToArray(),
		_ => []
	};

	LobbyChoice[] Shared =>
	[
		new( "CHARACTER", "Who you are in the game. Everyone picks their own.", () => Show( LobbyPage.People, Math.Max( 0, Array.IndexOf( People, MyWish ) ) ), TitleOf( MyWish ).Split( '(' )[0].Trim().ToUpperInvariant() ),
		new( "INVITE FRIENDS", "Your friends join this lobby, and come along when the game starts.", Invite ),
		new( "LEAVE LOBBY", Networking.IsHost ? "Close the lobby for everyone and go back to Sandbox." : "Go back to Sandbox. The key opens the lobby again.", LeaveLobby )
	];

	static void Invite() => Game.Overlay.ShowFriendsList( new Sandbox.Modals.FriendsListModalOptions { ShowOnlineMembers = true, ShowOfflineMembers = false } );

	void PickRegion( LobbyPlace region )
	{
		_region = region.Region;
		var places = Here.Where( x => x.Region == _region ).ToArray();
		if ( places.Length == 1 ) PickPlace( places[0] );
		else Show( LobbyPage.Places, Math.Max( 0, Array.FindIndex( places, x => x.Map == LobbyMap ) ) );
	}

	void PickPlace( LobbyPlace place )
	{
		if ( Networking.IsHost ) LobbyMap = place.Map;
		Show( LobbyPage.Main );
	}

	void PickPerson( Soldier soldier )
	{
		MovementSystem.MyCharacter = soldier.ToString();
		TellLobby( soldier.ToString(), LobbyReady.GetValueOrDefault( MyId ) );
		Show( LobbyPage.Main );
	}

	void TellLobby( string person, bool ready )
	{
		_sinceTold = 0;
		Register( person, ready );
	}

	/// <summary>Everyone says who they are and whether they're ready.</summary>
	[Rpc.Host]
	static void Register( string person, bool ready )
	{
		if ( Current is not { LobbyOpen: true } mode || !Enum.TryParse( person, out Soldier soldier ) || !Enum.IsDefined( soldier ) ) return;
		var id = Rpc.Caller?.Id ?? MyId;
		if ( mode.LobbyPeople.GetValueOrDefault( id ) != person ) mode.LobbyPeople[id] = person;
		if ( mode.LobbyReady.GetValueOrDefault( id ) != ready ) mode.LobbyReady[id] = ready;
	}

	void CountDown()
	{
		if ( !LobbyOpen || LobbyCount < 0 || !_lobbyStep ) return;
		_lobbyStep = 1;
		if ( --LobbyCount >= 0 )
		{
			Tick();
			return;
		}
		StartLobby();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Tick()
	{
		if ( Current is { IsInLobby: true } ) Mount?.Sounds?.PlayFlat( "uin_timer" );
	}

	/// <summary>Take everyone to the map that was picked. The scene starts anew, the same way as when Sandbox is started on it.</summary>
	async void StartLobby()
	{
		if ( MapKind.Find( LobbyMap ) is not { } kind || _leaving ) return;
		Horde = kind.Id == "zm_nuked" ? Horde.Nuketown : Horde.TranZit;
		bool same = Scene.GetAllComponents<MapFiller>().Any( x => x.Map == kind.Id && x.IsReady );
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
		// Not the one that doesn't wait, which looks for the map before it can be found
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
		// The rounds are off again after the way here
		if ( _fromLobby && Networking.IsHost && !_leaving && Map is not null )
		{
			if ( !Enabled ) Enabled = true;
			if ( Phase == RoundPhase.Off ) _sinceOff = 0;
			else if ( _sinceOff > SettleTime ) _fromLobby = false;
		}
		if ( Map is not { } map || map == _ownMap || !Me.IsValid() ) return;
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
		var filler = Scene.GetAllComponents<MapFiller>().FirstOrDefault( x => !x.IsReady );
		bool waits = filler is null && Networking.IsHost && _fromLobby && Phase == RoundPhase.Off && Map is not null;
		if ( filler is null && !waits )
		{
			_loadSong?.Stop( 1 );
			_loadSong = null;
			if ( _hidesForMap && Phase == RoundPhase.Off ) HideSandbox( false );
			_hidesForMap = false;
			return;
		}
		if ( MapKind.Find( (filler ?? Map).Map ) is not { } kind ) return;
		_hidesForMap = true;
		HideSandbox( true );
		_loadSong ??= mount.Sounds?.StartFlat( $"mus_load_{kind.Zone}" );
		using var hud = Scene.Camera.BeginHud();
		float unit = LobbyUnit;
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black );
		Cover( hud, mount, kind.LoadPicture );
		var place = LobbyPlace.Find( kind.Id );
		Shade( hud, new Rect( 0, Screen.Height - 104 * unit, Screen.Width, 104 * unit ), Color.Black.WithAlpha( 0.6f ) );
		Write( hud, mount, Words( place.Name ), LobbyX( 60 ), Screen.Height - 70 * unit, 46 * unit, Color.White, 0 );
		Write( hud, mount, Words( place.Mode ), LobbyX( 60 ), Screen.Height - 32 * unit, 24 * unit, Pale, 0 );
		Write( hud, mount, (waits ? "WAITING FOR OTHER PLAYERS" : "LOADING") + new string( '.', 1 + (int)(RealTime.Now * 2) % 3 ), LobbyX( 940 ), Screen.Height - 50 * unit, 26 * unit, Orange, 0 );
	}

	bool _hidesForMap;

	/// <summary>Fill the screen with a picture that is meant for wide ones.</summary>
	static void Cover( Painter hud, GameMount mount, string name )
	{
		float wide = MathF.Max( Screen.Width, Screen.Height * 16 / 9f ), high = wide * 9 / 16;
		Picture( hud, mount, name, new Rect( (Screen.Width - wide) / 2, (Screen.Height - high) / 2, wide, high ), Color.White );
	}

	void DrawLobby()
	{
		if ( !IsInLobby || !_lobby.IsReady || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		HideSandbox( true );
		using var hud = Scene.Camera.BeginHud();
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black );
		if ( _lobby.View is { IsValid: true } view ) hud.Texture( view, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White );
		float unit = LobbyUnit, left = LobbyX( LobbyLeft ), drift = RealTime.Now * 14 % 2048;
		var here = LobbyPlace.Find( LobbyMap );
		for ( int i = 0; i < 3; i++ ) Picture( hud, mount, "menu_zm_map_fog", new Rect( (i * 2048 - drift) * unit, Screen.Height - 330 * unit, 2048 * unit, 400 * unit ), Color.White.WithAlpha( 0.8f ) );
		Shade( hud, new Rect( 0, 0, LobbyX( LobbyLeft + LobbyWidth + 6 ), Screen.Height ), Color.Black.WithAlpha( 0.5f ) );
		Picture( hud, mount, "menu_zm_title_screen", new Rect( LobbyX( LobbyLeft - 20 ), 4 * unit, 240 * unit, 120 * unit ), Color.White );
		Write( hud, mount, _lobbyPage switch { LobbyPage.Regions => "SELECT MAP", LobbyPage.Places => Words( _region ), LobbyPage.Options => "GAME OPTIONS", LobbyPage.People => "CHARACTER", _ => "LOBBY" }, left, 144 * unit, 38 * unit, Color.White, 0 );

		var choices = LobbyChoices;
		float text = (_lobbyPage == LobbyPage.People ? 22 : 28) * unit;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = LobbyPlaceOf( i );
			bool chosen = i == _lobbyChoice;
			if ( chosen ) Picture( hud, mount, "menu_button_backing_highlight", place, Orange.WithAlpha( 0.4f ) );
			var color = !choices[i].Works ? Color.White.WithAlpha( 0.3f ) : chosen ? Orange : Color.White;
			Write( hud, mount, choices[i].Text, left, place.Center.y, text, color, 0 );
			if ( choices[i].Value is { } value ) Write( hud, mount, value, place.Right - 10 * unit, place.Center.y, text * 0.85f, chosen ? Orange : Pale, 1 );
		}
		float y = (LobbyTop + choices.Length * LobbyRow + 14) * unit;
		if ( choices.ElementAtOrDefault( _lobbyChoice )?.About is { Length: > 0 } about )
		{
			Shade( hud, new Rect( left, y, (LobbyWidth - 28) * unit, MathF.Max( 1, unit ) ), Orange.WithAlpha( 0.6f ) );
			Paragraph( hud, mount, about, left, y + 16 * unit, (LobbyWidth - 28) * unit, 20 * unit, Pale );
		}

		if ( _lobbyPage is LobbyPage.Regions or LobbyPage.Places ) DrawSigns( hud, mount, unit );
		else DrawParty( hud, mount, unit );
		var shown = _lobbyPage switch { LobbyPage.Regions => Regions.ElementAtOrDefault( _lobbyChoice ), LobbyPage.Places => Here.Where( x => x.Region == _region ).ElementAtOrDefault( _lobbyChoice ), _ => null } ?? here;
		DrawCard( hud, mount, shown, unit );
		Write( hud, mount, "ESC", left, Screen.Height - 34 * unit, 20 * unit, KeyColor, 0 );
		Write( hud, mount, _lobbyPage == LobbyPage.Main ? "Leave" : "Back", left + 40 * unit, Screen.Height - 34 * unit, 20 * unit, Pale, 0 );
		if ( LobbyCount >= 0 ) Write( hud, mount, $"GAME STARTS IN {LobbyCount}", LobbyX( 640 ), 60 * unit, 40 * unit, KeyColor, 0.5f );
		else if ( !Networking.IsHost ) Write( hud, mount, LobbyOpen ? "Waiting for the host to start" : "The host isn't in the lobby", LobbyX( 640 ), 60 * unit, 24 * unit, Pale, 0.5f );
	}

	void DrawSigns( Painter hud, GameMount mount, float unit )
	{
		var regions = Regions;
		string chosen = _lobbyPage == LobbyPage.Places ? _region : regions.ElementAtOrDefault( _lobbyChoice )?.Region;
		foreach ( var region in regions.OrderBy( x => x.Region == chosen ) )
		{
			if ( _lobby.PointOn( region ) is not { } at ) continue;
			bool mine = region.Region == chosen;
			float size = (mine ? 74 : 44) * unit;
			Picture( hud, mount, region.Sign, new Rect( at.x - size / 2, at.y - size / 2, size, size ), mine ? Color.White : Color.White.WithAlpha( 0.65f ) );
			if ( mine ) Write( hud, mount, Words( region.Region ), at.x, at.y + size / 2 + 14 * unit, 26 * unit, Orange, 0.5f );
		}
	}

	/// <summary>Everyone who's here, and who they'll be.</summary>
	void DrawParty( Painter hud, GameMount mount, float unit )
	{
		var everyone = Connection.All.OrderByDescending( x => x.IsHost ).ThenBy( x => x.ConnectionTime ).ToArray();
		float left = LobbyX( LobbyRight ), wide = (LobbyEdge - LobbyRight) * unit, y = 92 * unit, high = 40 * unit;
		Write( hud, mount, "PLAYERS", left, y, 26 * unit, Color.White, 0 );
		Write( hud, mount, $"{everyone.Length}/{Math.Max( everyone.Length, Networking.MaxPlayers )}", left + wide, y, 22 * unit, Pale, 1 );
		y += 20 * unit;
		for ( int i = 0; i < Math.Min( everyone.Length, LobbyRows ); i++ )
		{
			var someone = everyone[i];
			bool mine = someone == Connection.Local;
			var row = new Rect( left, y, wide, high );
			Shade( hud, row, (mine ? new Color( 0.35f, 0.16f, 0.05f ) : new Color( 0.1f, 0.09f, 0.09f )).WithAlpha( 0.8f ) );
			Picture( hud, mount, "menu_zm_gamertag", row, Color.White );
			Write( hud, mount, Fit( mount, someone.DisplayName, 23 * unit, wide * 0.52f ), left + 14 * unit, row.Center.y, 23 * unit, PlayerColors[i % PlayerColors.Length], 0 );
			string who = LobbyPeople.TryGetValue( someone.Id, out var name ) && Enum.TryParse( name, out Soldier soldier ) ? TitleOf( soldier ).Split( '(' )[0].Trim() : "";
			Write( hud, mount, who, row.Right - 38 * unit, row.Center.y, 18 * unit, Pale, 1 );
			Picture( hud, mount, IsReadyIn( this, someone ) ? "menu_lobby_ready" : "menu_lobby_not_ready", new Rect( row.Right - 30 * unit, row.Center.y - 9 * unit, 18 * unit, 18 * unit ), Color.White );
			y += high + 4 * unit;
		}
		if ( everyone.Length > LobbyRows ) Write( hud, mount, $"and {everyone.Length - LobbyRows} more", left + 14 * unit, y + 10 * unit, 18 * unit, Pale, 0 );
	}

	/// <summary>The map that was picked, and how it's played.</summary>
	void DrawCard( Painter hud, GameMount mount, LobbyPlace place, float unit )
	{
		float size = 208 * unit, left = LobbyX( LobbyEdge ) - size, top = Screen.Height - 60 * unit - size;
		Shade( hud, new Rect( left, top, size, size ), Color.Black.WithAlpha( 0.7f ) );
		Picture( hud, mount, place.View, new Rect( left + 6 * unit, top + 6 * unit, size - 12 * unit, size - 50 * unit ), Color.White );
		Picture( hud, mount, "menu_zm_map_frame", new Rect( left, top, size, size ), Color.White );
		Write( hud, mount, Words( place.Name ), left + size / 2, top + size - 41 * unit, 25 * unit, Color.White, 0.5f );
		Write( hud, mount, $"{Words( place.Mode )} - ROUND {FirstRound}", left + size / 2, top + size - 19 * unit, 17 * unit, Pale, 0.5f );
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

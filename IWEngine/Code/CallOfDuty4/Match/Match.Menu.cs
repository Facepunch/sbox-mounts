using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// The menu behind the escape key
public sealed partial class Match
{
	enum MenuPage { Closed, Main, Team, Kit, End, Strike, Extra }
	sealed record MenuChoice( string Text, Action Pick, string Icon = null, string Value = null, bool Works = true, bool Gap = false );

	const float MenuTop = 204, MenuStep = 24;

	MenuPage _page;
	int _choice, _way;
	bool _agrees = true;
	Vector2 _mouse;
	GameObject _screen;
	readonly Game.Overlay _overlay = new();

	bool IsMenuOpen => _page != MenuPage.Closed;

	MenuChoice[] MenuChoices => _page switch
	{
		MenuPage.Main => MainChoices,
		MenuPage.Team => [.. new[] { 2, 1, 0 }.Select( x => new MenuChoice( x == 0 ? TeamTitles[0] : SoldierKind.NationTitle( NationOf( (Team)x ) ), () => JoinTeam( x ), Gap: x == 0 ) ), new( Words( "MENU_BACK", "Back" ), () => Turn( MenuPage.Main ) )],
		MenuPage.Kit => [.. KitButtons.Select( x => new MenuChoice( x.Text, x.Pick, null, null, x.Works ) )],
		MenuPage.Extra => ExtraPage.Choices,
		MenuPage.End => [new( Words( "MENU_YES", "Yes" ), EndMatch ), new( Words( "MENU_NO", "No" ), () => Turn( MenuPage.Main ) )],
		_ => []
	};

	MenuChoice[] MainChoices =>
		[
			new( Words( "MPUI_CHOOSE_CLASS", "Choose Class" ), () => OpenKit( KitPage.Choose ) ),
			new( Words( "MPUI_CREATE_A_CLASS", "Create a Class" ), () => OpenKit( KitPage.Slots ), null, IsClassOpen( GameClasses ) ? null : Career.Missing( Ranks.ClassFeature ), IsClassOpen( GameClasses ) ),
			new( Words( "MPUI_CHALLENGES", "Challenges" ), () => OpenKit( KitPage.Tiers ), null, HasChallenges ? null : Career.Missing( Ranks.ChallengeFeature ), HasChallenges ),
			.. IsTeams && !IsExtra ? new MenuChoice[] { new( "Change Team", () => Turn( MenuPage.Team ) ) } : [],
			new( Words( "MENU_OPTIONS", "Options" ), () => Game.Overlay.ShowSettingsModal() ),
			new( "s&box Menu", () => Game.Overlay.ShowPauseMenu(), Gap: true ),
			.. Networking.IsHost ? new MenuChoice[] { new( "Lobby", EnterLobby ) } : [],
			new( Networking.IsHost ? "End Match" : Words( "MENU_LEAVE_GAME", "Leave Game" ), () => Turn( MenuPage.End ) ),
			new( Words( "MENU_BACK", "Back" ), CloseMenu )
		];

	void JoinTeam( int team )
	{
		MyTeam = team;
		_nextTell = 0;
		CloseMenu();
	}


	void EndMatch()
	{
		CloseMenu();
		if ( !Networking.IsHost )
		{
			Game.Close();
			return;
		}
		if ( Phase == MatchPhase.Over ) Enabled = false;
		_ends = true;
		Finish();
	}

	/// <summary>Goes before everything else that looks at the keys, except for the lobby.</summary>
	void ReadMenu()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		_showsBoard = false;
		if ( !ClassicHud || Phase == MatchPhase.Off )
		{
			if ( IsMenuOpen ) CloseMenu();
			return;
		}
		bool covered = _overlay.IsOpen || _overlay.IsPauseMenuOpen;
		if ( Input.EscapePressed && !covered && !IsInLobby )
		{
			Input.EscapePressed = false;
			if ( _page is MenuPage.Main or MenuPage.Strike ) CloseMenu();
			else if ( _page == MenuPage.Kit ) LeaveKit();
			else if ( _page == MenuPage.Extra ) LeaveExtraPage();
			else Turn( MenuPage.Main );
		}
		_showsBoard = !IsMenuOpen && !IsInLobby && Input.Down( BoardKey );
		// Before Sandbox's own scoreboard sees it
		Input.SetAction( BoardKey, false );
		if ( _page == MenuPage.Strike && !CanAimStrike ) CloseMenu();
		if ( !covered ) ReadExtraPage();
		if ( IsMenuOpen && !covered && _page != MenuPage.Strike ) Navigate();
		KeepTime();
		HoldKeys();
	}

	void Navigate()
	{
		if ( IsTyping )
		{
			ReadTyping( ref _agrees );
			return;
		}
		int count = MenuChoices.Length;
		// Holding a key back makes it count as pressed again, so this keeps track by itself
		int way = (Input.Down( "Backward" ) || Input.Keyboard.Down( "DOWN" ) ? 1 : 0) - (Input.Down( "Forward" ) || Input.Keyboard.Down( "UP" ) ? 1 : 0), step = way == _way ? 0 : way;
		bool agrees = Input.Down( "Jump" ) || Input.Keyboard.Down( "ENTER" ), picks = agrees && !_agrees;
		(_way, _agrees) = (way, agrees);
		if ( step != 0 ) Point( (_choice + step + count) % count );
		if ( Mouse.Position != _mouse )
		{
			_mouse = Mouse.Position;
			if ( MenuUnder( _mouse ) is { } pointed ) Point( pointed );
		}
		if ( picks ) PickInMenu();
	}

	void Point( int choice )
	{
		if ( choice == _choice ) return;
		_choice = choice;
		Mount?.Sounds?.PlayFlat( MoveSound );
	}

	void PickInMenu()
	{
		if ( MenuChoices.ElementAtOrDefault( _choice ) is not { Works: true } choice ) return;
		Mount?.Sounds?.PlayFlat( PickSound );
		choice.Pick();
	}

	internal void Click()
	{
		if ( IsGunMenuOpen )
		{
			ClickGuns();
			return;
		}
		if ( _page == MenuPage.Strike )
		{
			PickStrike( Mouse.Position );
			return;
		}
		if ( MenuUnder( Mouse.Position ) is not { } pointed )
		{
			if ( _page == MenuPage.Kit ) ClickBeside( Mouse.Position );
			return;
		}
		_choice = pointed;
		PickInMenu();
	}

	Rect MenuPlaceOf( int choice ) => _page == MenuPage.End ? new( Screen.Width / 2 - 160 * Unit, (242 + choice * 20) * Unit, 320 * Unit, 18 * Unit ) : PlaceIn( MenuChoices, choice );

	/// <summary>Where something in a list at the left of the middle is. The last one is the way back, at the lower edge.</summary>
	static Rect PlaceIn( MenuChoice[] choices, int choice )
	{
		float left = Screen.Width / 2 - 320 * Unit;
		if ( choice == choices.Length - 1 ) return new( left + 66 * Unit, 454 * Unit, 60 * Unit, 20 * Unit );
		int gaps = choices.Take( choice + 1 ).Count( x => x.Gap );
		return new( left, (MenuTop + choice * MenuStep + gaps * 10) * Unit, 220 * Unit, 22 * Unit );
	}

	int? MenuUnder( Vector2 mouse )
	{
		if ( _page == MenuPage.Kit ) return KitUnder( mouse );
		int count = MenuChoices.Length;
		for ( int i = 0; i < count; i++ ) if ( MenuPlaceOf( i ).IsInside( mouse ) ) return i;
		return null;
	}

	void Turn( MenuPage page )
	{
		if ( !IsMenuOpen ) Mount?.Sounds?.PlayFlat( PickSound );
		// Whatever is held already doesn't count
		_agrees = true;
		_page = page;
		// Nobody should end their match by accident
		_choice = page switch { MenuPage.End => 1, MenuPage.Team => 2 - MyTeam, _ => 0 };
		_mouse = Mouse.Position;
		if ( !_screen.IsValid() ) _screen = MenuScreen.Open( Scene, Click );
	}

	void CloseMenu()
	{
		CloseLayers();
		_page = MenuPage.Closed;
		if ( _screen.IsValid() ) _screen.Destroy();
		_screen = null;
		Input.Suppressed = false;
		KeepTime();
	}

	void DrawMenu( Painter hud, GameMount mount )
	{
		float unit = Unit, middle = Screen.Width / 2;
		if ( _page == MenuPage.Strike )
		{
			DrawStrikeMap( hud, mount );
			return;
		}
		if ( _page == MenuPage.Kit )
		{
			DrawKitScreen( hud, mount, _choice );
			return;
		}
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.45f ) );
		DrawBands( hud, mount, _page switch { MenuPage.Team => "CHOOSE TEAM", MenuPage.Extra => ExtraPage.Title, _ => "OPTIONS" } );
		var nation = NationOf( MyId );
		Picture( hud, SoldierKind.FlagOf( nation ), AtLeft( 10, 58, 128, 128 ), Color.White.WithAlpha( 0.28f ) );
		Stand( hud, mount, SoldierKind.NationTitle( nation ), 10 * unit, 196 * unit, KitLarge * unit, Color.White.WithAlpha( 0.2f ) );

		// What is played
		Picture( hud, "line_horizontal", new Rect( middle - 212 * unit, 48 * unit, 400 * unit, 0.5f * unit ), Color.White.WithAlpha( 0.85f ) );
		Picture( hud, "line_horizontal", new Rect( middle - 182 * unit, 49 * unit, 340 * unit, 10 * unit ), new Color( 0.4f, 0.6f, 1, 0.75f ) );
		Picture( hud, "line_horizontal", new Rect( middle - 212 * unit, 60 * unit, 400 * unit, 0.5f * unit ), Color.White.WithAlpha( 0.85f ) );
		Stand( hud, mount, GameTitle, middle, 64 * unit, 28 * unit, Color.White.WithAlpha( 0.85f ), 0.5f );
		Stand( hud, mount, IsExtra ? Extra?.Goal ?? "" : HasGoals ? Words( Played switch { MatchMode.Domination => "OBJECTIVES_DOM", MatchMode.Sabotage => "OBJECTIVES_SAB", MatchMode.Headquarters => "OBJECTIVES_KOTH", _ => TeamOf( MyId ) == Attackers ? "OBJECTIVES_SD_ATTACKER" : "OBJECTIVES_SD_DEFENDER" } ) : IsTeams ? Words( "MENU_KILL_PLAYERS_ON_THE_OPPOSING", "Kill players on the opposing team." ) : Words( "MENU_KILL_EVERYONE_FIRST_PLAYER", "Kill everyone." ), middle, 84 * unit, KitSmall * unit, Color.White.WithAlpha( 0.75f ), 0.5f );
		DrawMapPanel( hud, mount );

		bool leaves = _page == MenuPage.End;
		var choices = leaves ? MainChoices : MenuChoices;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = PlaceIn( choices, i );
			if ( choices[i].Gap ) Picture( hud, "gradient_fadein", new Rect( place.Left, place.Top - 10 * unit, 214.5f * unit, 8 * unit ), new Color( 0.9f, 0.9f, 1, 0.07f ) );
			DrawKitButton( hud, mount, new( place, choices[i].Text, null, null, choices[i].Works ), !leaves && i == _choice, false, i == choices.Length - 1 );
			if ( choices[i].Value is { } value ) Write( hud, mount, value, place.Right + 6 * unit, place.Center.y, 13 * unit, KitGrey, 0 );
		}
		if ( !leaves ) return;
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.28f ) );
		Frame( hud, new Rect( middle - 162 * unit, 198 * unit, 324 * unit, 84 * unit ), new Color( 0.2f, 0.2f, 0.22f ) );
		Write( hud, mount, Networking.IsHost ? "End this match?" : Words( "MENU_ARE_YOU_SURE_QUIT", "Are you sure you want to quit?" ), middle, 212 * unit, KitLarge * unit, KitGrey, 0.5f );
		for ( int i = 0; i < MenuChoices.Length; i++ ) DrawKitButton( hud, mount, new( MenuPlaceOf( i ), MenuChoices[i].Text, null ), i == _choice, true );
	}

	/// <summary>What frames all of the game's menus: a title in gold in the corner, and a strip along the lower edge.</summary>
	static void DrawBands( Painter hud, GameMount mount, string title )
	{
		float unit = Unit;
		Picture( hud, "gradient_top", new Rect( 0, 0, Screen.Width, 75 * unit ), Color.White );
		Picture( hud, "gradient_bottom", new Rect( 0, 405 * unit, Screen.Width, 75 * unit ), Color.White );
		Shade( hud, AtLeft( 0, 0, 258, 32 ), KitBand );
		Picture( hud, "button_highlight_end", AtLeft( 258, 0, 16, 32 ), KitBand );
		Shade( hud, new Rect( 0, 448 * unit, Screen.Width, 32 * unit ), KitBand );
		Write( hud, mount, title, 12 * unit, 17 * unit, 28 * unit, KitGold, 0 );
	}

	/// <summary>The map from above at the right, under its name.</summary>
	void DrawMapPanel( Painter hud, GameMount mount )
	{
		if ( Map is null || MapKind.Find( Map.Map ) is not { } kind || StrikeMap is not { } map ) return;
		float unit = Unit, shrinks = 240 * unit / MathF.Max( map.Frame.Width, map.Frame.Height );
		var room = AtRight( -260, 135, 240, 240 );
		var size = map.Frame.Size * shrinks;
		Shade( hud, room, Color.Black.WithAlpha( 0.35f ) );
		DrawWholeMap( hud, (new Rect( room.Center - size / 2, size ), map.NorthWest, map.SouthEast) );
		var strip = AtRight( -260, 114, 240, 20 );
		Shade( hud, strip, Color.Black.WithAlpha( 0.3f ) );
		Picture( hud, "gradient_fadein", strip, new Color( 0.9f, 0.95f, 1, 0.4f ) );
		Picture( hud, "ui_perforation", AtRight( -98, 114, 80, 20 ), Color.White );
		Stand( hud, mount, kind.Title, Screen.Width - 255 * unit, 133 * unit, KitLarge * unit, Color.White.WithAlpha( 0.7f ) );
		Picture( hud, "gradient_fadein", AtRight( -260, 376, 240, 6 ), new Color( 0.9f, 0.95f, 1, 0.35f ) );
	}
}

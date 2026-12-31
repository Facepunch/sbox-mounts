namespace IWEngine.WorldAtWar;

// The menu behind the escape key, which stops time for those who play alone. Places and colors are those of the original
public sealed partial class ZombiesMode
{
	enum MenuPage { Closed, Main, Restart, End }
	sealed record MenuChoice( string Text, Action Pick );

	/// <summary>All from the right edge or the top, for a screen that is as high as <see cref="ScreenHeight"/>.</summary>
	const float MenuBar = 96, MenuFoot = 629, MenuEdge = 400, MenuWidth = 328, MenuTop = 118, MenuStep = 32, MenuHigh = 33, MenuText = 28, MenuInset = 32;

	MenuPage _page;
	int _choice, _way;
	bool _agrees = true;
	/// <summary>The rounds don't start over after this game.</summary>
	bool _ends;
	Vector2 _mouse;
	GameObject _screen;

	bool IsMenuOpen => _page != MenuPage.Closed;

	MenuChoice[] MenuChoices => _page switch
	{
		MenuPage.Main =>
		[
			new( Words( "MENU_ZOMBIE_RESUMEGAME", "RESUME CARNAGE" ), CloseMenu ),
			new( Words( "MENU_OPTIONS_CAP", "OPTIONS" ), () => Game.Overlay.ShowSettingsModal() ),
			.. Networking.IsHost ? new MenuChoice[] { new( Words( "MENU_RESTART_LEVEL_CAP", "RESTART LEVEL" ), () => Turn( MenuPage.Restart ) ), new( Words( "MENU_LOBBY", "Lobby" ).ToUpperInvariant(), EnterLobby ) } : [],
			new( "S&BOX MENU", () => Game.Overlay.ShowPauseMenu() ),
			new( EndTitle, () => Turn( MenuPage.End ) )
		],
		MenuPage.Restart => [new( Words( "MENU_YES", "Yes" ).ToUpperInvariant(), StartOver ), new( Words( "MENU_NO", "No" ).ToUpperInvariant(), () => Turn( MenuPage.Main ) )],
		MenuPage.End => [new( Words( "MENU_YES", "Yes" ).ToUpperInvariant(), EndGame ), new( Words( "MENU_NO", "No" ).ToUpperInvariant(), () => Turn( MenuPage.Main ) )],
		_ => []
	};

	static string EndTitle => Networking.IsHost ? Words( "MPUI_END_GAME_CAP", "END GAME" ) : Words( "MPUI_LEAVE_GAME_CAP", "LEAVE GAME" );

	/// <summary>Goes before everything else that looks at the keys, except for the lobby.</summary>
	void ReadMenu()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		_showsBoard = false;
		if ( !ClassicHud || Phase == RoundPhase.Off || Networking.IsHost && !Enabled )
		{
			if ( IsMenuOpen ) CloseMenu();
			return;
		}
		bool covered = _overlay.IsOpen || _overlay.IsPauseMenuOpen;
		if ( Input.EscapePressed && !covered && !IsInLobby )
		{
			Input.EscapePressed = false;
			if ( _page == MenuPage.Main ) CloseMenu();
			else Turn( MenuPage.Main );
		}
		_showsBoard = !IsMenuOpen && !IsInLobby && Input.Down( BoardKey );
		// Before Sandbox's own scoreboard sees it
		Input.SetAction( BoardKey, false );
		if ( IsMenuOpen && !covered ) Navigate();
		KeepTime();
		HoldKeys();
	}

	void Navigate()
	{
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
		if ( MenuChoices.ElementAtOrDefault( _choice ) is not { } choice ) return;
		Mount?.Sounds?.PlayFlat( PickSound );
		choice.Pick();
	}

	internal void Click()
	{
		if ( MenuUnder( Mouse.Position ) is not { } pointed ) return;
		_choice = pointed;
		PickInMenu();
	}

	static Rect MenuPlaceOf( int choice, float unit ) => new( Screen.Width - MenuEdge * unit, (MenuTop + choice * MenuStep) * unit, MenuWidth * unit, MenuHigh * unit );

	int? MenuUnder( Vector2 mouse )
	{
		int count = MenuChoices.Length;
		for ( int i = 0; i < count; i++ ) if ( MenuPlaceOf( i, Screen.Height / ScreenHeight ).IsInside( mouse ) ) return i;
		return null;
	}

	void Turn( MenuPage page )
	{
		if ( !IsMenuOpen )
		{
			// Whatever is held already doesn't count
			_agrees = true;
			Mount?.Sounds?.PlayFlat( PickSound );
		}
		_page = page;
		// Nobody should end their game by accident
		_choice = page == MenuPage.Main ? 0 : 1;
		_mouse = Mouse.Position;
		if ( !_screen.IsValid() ) _screen = MenuScreen.Open( Scene, Click );
	}

	void CloseMenu()
	{
		_page = MenuPage.Closed;
		if ( _screen.IsValid() ) _screen.Destroy();
		_screen = null;
		Input.Suppressed = false;
		KeepTime();
	}

	void EndGame()
	{
		CloseMenu();
		if ( !Networking.IsHost )
		{
			Game.Close();
			return;
		}
		if ( Phase == RoundPhase.Over )
		{
			Enabled = false;
			return;
		}
		Finish();
		_ends = true;
	}

	void DrawMenu( Painter hud, GameMount mount, float unit )
	{
		float wide = Screen.Width, right = wide - (MenuEdge - MenuWidth + MenuInset) * unit, line = MathF.Max( 1, 1.5f * unit );
		Shade( hud, new Rect( 0, 0, wide, Screen.Height ), Color.Black.WithAlpha( 0.65f ) );
		Shade( hud, new Rect( 0, 0, wide, MenuBar * unit ), Color.Black );
		Shade( hud, new Rect( 0, MenuFoot * unit, wide, Screen.Height - MenuFoot * unit ), Color.Black );
		foreach ( float at in new[] { MenuBar, MenuFoot } ) Picture( hud, mount, "menu_white_line_faded", new Rect( 0, at * unit, wide, line ), new Color( 0.5f, 0.5f, 0.5f, 0.65f ) );

		Write( hud, mount, _page switch { MenuPage.Restart => Words( "MENU_RESTART_LEVEL_Q", "Restart Level?" ), MenuPage.End => EndTitle, _ => Words( "MENU_PAUSED_CAP", "PAUSED" ) }, right, 62 * unit, 40 * unit, Color.White, 1 );
		var choices = MenuChoices;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = MenuPlaceOf( i, unit );
			bool chosen = i == _choice;
			Picture( hud, mount, chosen ? "menu_button_backing_highlight_right" : "menu_button_backing_right", place, chosen ? new Color( 0.9f, 0.95f, 1, 0.5f ) : new Color( 0.1f, 0.1f, 0.1f, 0.5f ) );
			Write( hud, mount, choices[i].Text, right, place.Center.y, MenuText * unit, chosen ? Color.White : MenuGrey, 1 );
		}
		if ( _page != MenuPage.Main )
		{
			string about = _page == MenuPage.Restart ? "Everyone starts again from the first round." : Networking.IsHost ? "This ends the game for everyone." : Words( "MENU_LEAVE_GAME_DESC", "Are you sure you want to leave this game?" );
			Write( hud, mount, about, right, (MenuTop + choices.Length * MenuStep + 26) * unit, 22 * unit, MenuGrey, 1 );
		}

		float foot = (MenuFoot + ScreenHeight) / 2 * unit, left = EdgeX * 2 * unit;
		Write( hud, mount, HordeName, left, foot, 30 * unit, Color.White, 0 );
		Write( hud, mount, $"Round {Round}", left + Measure( mount, HordeName, 30 * unit ) + 18 * unit, foot, 26 * unit, MenuGold, 0 );
		Write( hud, mount, IsAlone ? "The game is paused" : "The game goes on while this is open", right, foot, 22 * unit, MenuGrey, 1 );
	}
}

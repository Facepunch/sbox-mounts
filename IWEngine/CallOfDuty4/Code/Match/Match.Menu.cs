namespace ModernWarfare;

// The menu behind the escape key
public sealed partial class Match
{
	enum MenuPage { Closed, Main, Team, Weapon, End }
	sealed record MenuChoice( string Text, Action Pick, string Icon = null );

	const float MenuLeft = 70, MenuTop = 120, MenuStep = 24, MenuWide = 260;

	MenuPage _page;
	int _choice, _way;
	bool _agrees = true;
	Vector2 _mouse;
	GameObject _screen;
	readonly Game.Overlay _overlay = new();

	bool IsMenuOpen => _page != MenuPage.Closed;

	MenuChoice[] MenuChoices => _page switch
	{
		MenuPage.Main =>
		[
			new( Words( "MENU_BACKTOGAME", "Back to Game" ), CloseMenu ),
			new( "Change Weapon", () => Turn( MenuPage.Weapon ) ),
			.. IsTeams ? new MenuChoice[] { new( "Change Team", () => Turn( MenuPage.Team ) ) } : [],
			new( Words( "MENU_OPTIONS", "Options" ), () => Game.Overlay.ShowSettingsModal() ),
			.. Networking.IsHost ? new MenuChoice[] { new( "Lobby", EnterLobby ) } : [],
			new( "s&box Menu", () => Game.Overlay.ShowPauseMenu() ),
			new( Networking.IsHost ? "End Match" : Words( "MENU_DISCONNECT", "Disconnect" ), () => Turn( MenuPage.End ) )
		],
		MenuPage.Team => [.. TeamTitles.Select( ( x, i ) => new MenuChoice( i == 0 ? x : SoldierKind.NationTitle( NationOf( (Team)i ) ), () => JoinTeam( i ) ) ), new( Words( "MENU_BACK", "Back" ), () => Turn( MenuPage.Main ) )],
		MenuPage.Weapon => [.. GunKind.Choices.Select( ( x, i ) => new MenuChoice( Mount?.GetGun( x )?.Title ?? x, () => TakeGun( i ), Mount?.GetGun( x )?.Weapon.KillIcon ) ), new( Words( "MENU_BACK", "Back" ), () => Turn( MenuPage.Main ) )],
		MenuPage.End => [new( Words( "MENU_YES", "Yes" ), EndMatch ), new( Words( "MENU_NO", "No" ), () => Turn( MenuPage.Main ) )],
		_ => []
	};

	void JoinTeam( int team )
	{
		MyTeam = team;
		_nextTell = 0;
		CloseMenu();
	}

	void TakeGun( int gun )
	{
		MyGun = gun;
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
		Finish();
		_ends = true;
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

	/// <summary>The long list of guns has to fit as well.</summary>
	float MenuGap => MathF.Min( MenuStep, 312f / Math.Max( 1, MenuChoices.Length ) );
	Rect MenuPlaceOf( int choice ) => new( (MenuLeft - 10) * Unit, (MenuTop + choice * MenuGap) * Unit, MenuWide * Unit, MenuGap * Unit );

	int? MenuUnder( Vector2 mouse )
	{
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
		_choice = page switch { MenuPage.End => 1, MenuPage.Weapon => MyGun, MenuPage.Team => MyTeam, _ => 0 };
		_mouse = Mouse.Position;
		if ( !_screen.IsValid() ) _screen = MenuScreen.Open( Scene );
	}

	void CloseMenu()
	{
		_page = MenuPage.Closed;
		if ( _screen.IsValid() ) _screen.Destroy();
		_screen = null;
		Input.Suppressed = false;
		KeepTime();
	}

	void DrawMenu( Painter hud, GameMount mount )
	{
		float unit = Unit;
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.6f ) );
		Shade( hud, new Rect( (MenuLeft - 20) * unit, 0, (MenuWide + 20) * unit, Screen.Height ), new Color( 0.09f, 0.08f, 0.06f, 0.85f ) );
		Shade( hud, new Rect( (MenuLeft + MenuWide) * unit, 0, unit, Screen.Height ), Grey.WithAlpha( 0.5f ) );
		Write( hud, mount, _page switch { MenuPage.Team => "Change Team", MenuPage.Weapon => "Change Weapon", MenuPage.End => Networking.IsHost ? "End this match?" : "Leave this game?", _ => "Call of Duty 4" }, MenuLeft * unit, 90 * unit, 28 * unit, Color.White, 0 );
		var choices = MenuChoices;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = MenuPlaceOf( i );
			bool chosen = i == _choice;
			if ( chosen ) Shade( hud, place, Color.White.WithAlpha( 0.08f ) );
			Write( hud, mount, choices[i].Text, MenuLeft * unit, place.Center.y, MathF.Min( 18, MenuGap * 0.85f ) * unit, chosen ? Gold : Color.White.WithAlpha( 0.9f ), 0 );
			if ( choices[i].Icon is { } icon ) Picture( hud, icon, new Rect( place.Right - 40 * unit, place.Top, place.Height * 2, place.Height ), Color.White );
		}
		string about = _page switch { MenuPage.Weapon => "You get it the next time you start.", MenuPage.Team => "You start over on the other side.", _ => IsAlone ? "The game is paused" : "The game goes on while this is open" };
		Write( hud, mount, about, MenuLeft * unit, 440 * unit, 12 * unit, Grey, 0 );
	}
}

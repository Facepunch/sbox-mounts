namespace BlackOps2;

// The menu behind the escape key, which stops time for those who play alone
public sealed partial class ZombiesMode
{
	enum MenuPage { Closed, Main, Restart, End }
	sealed record Choice( string Text, Action Pick );

	const float MenuLeft = 84, MenuTitle = 112, MenuTop = 190, MenuStep = 38, MenuWidth = 330, MenuText = 30;
	static Color Orange => new( 1, 0.41f, 0.06f );

	/// <summary>The engine only tells what is open through one of these.</summary>
	readonly Game.Overlay _overlay = new();
	MenuPage _page;
	int _choice, _way;
	bool _agrees = true;
	Vector2 _mouse;
	GameObject _screen;
	float? _speed;
	Vector3? _start;
	bool _ends;

	/// <summary>Whether nobody else would have to wait.</summary>
	static bool IsAlone => Networking.IsHost && Connection.All.Count <= 1;
	bool IsMenuOpen => _page != MenuPage.Closed;

	Choice[] Choices => _page switch
	{
		MenuPage.Main when Networking.IsHost => [new( "RESUME GAME", CloseMenu ), new( "RESTART LEVEL", () => Turn( MenuPage.Restart ) ), new( "LOBBY", EnterLobby ), new( "OPTIONS", ShowOptions ), new( "S&BOX MENU", ShowSandbox ), new( "END GAME", () => Turn( MenuPage.End ) )],
		MenuPage.Main => [new( "RESUME GAME", CloseMenu ), new( "OPTIONS", ShowOptions ), new( "S&BOX MENU", ShowSandbox ), new( "LEAVE GAME", () => Turn( MenuPage.End ) )],
		MenuPage.Restart => [new( "YES", StartOver ), new( "NO", () => Turn( MenuPage.Main ) )],
		MenuPage.End => [new( "YES", EndGame ), new( "NO", () => Turn( MenuPage.Main ) )],
		_ => []
	};

	static void ShowOptions() => Game.Overlay.ShowSettingsModal();
	static void ShowSandbox() => Game.Overlay.ShowPauseMenu();

	/// <summary>Goes before everything else that looks at the keys.</summary>
	void ReadMenu()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		_showsBoard = false;
		if ( Phase == RoundPhase.Off ) _start = null;
		else if ( Me is { } me ) _start ??= me.WorldPosition;
		if ( !ClassicHud || Phase == RoundPhase.Off || Networking.IsHost && !Enabled )
		{
			if ( IsMenuOpen || _speed is not null ) CloseMenu();
			HoldKeys();
			return;
		}

		bool covered = _overlay.IsOpen || _overlay.IsPauseMenuOpen;
		if ( Input.EscapePressed && !covered )
		{
			Input.EscapePressed = false;
			if ( _page is MenuPage.Closed or MenuPage.Main ) Turn( IsMenuOpen ? MenuPage.Closed : MenuPage.Main );
			else Turn( MenuPage.Main );
		}
		_showsBoard = !IsMenuOpen && Input.Down( BoardKey );
		Input.SetAction( BoardKey, false );
		if ( IsMenuOpen && !covered ) Navigate();
		KeepTime();
		HoldKeys();
	}

	void Navigate()
	{
		var choices = Choices;
		// Holding a key back makes it count as pressed again, so this keeps track by itself
		int way = (Input.Down( "Backward" ) || Input.Keyboard.Down( "DOWN" ) ? 1 : 0) - (Input.Down( "Forward" ) || Input.Keyboard.Down( "UP" ) ? 1 : 0), step = way == _way ? 0 : way;
		bool agrees = Input.Down( "Jump" ) || Input.Keyboard.Down( "ENTER" ), picks = agrees && !_agrees;
		(_way, _agrees) = (way, agrees);
		if ( step != 0 ) Point( (_choice + step + choices.Length) % choices.Length );
		if ( Mouse.Position != _mouse )
		{
			_mouse = Mouse.Position;
			if ( Under( _mouse ) is { } pointed ) Point( pointed );
		}
		if ( picks ) Pick();
	}

	void Point( int choice )
	{
		if ( choice == _choice ) return;
		_choice = choice;
		Mount?.Sounds?.PlayFlat( "cac_main_nav" );
	}

	void Pick()
	{
		if ( Choices.ElementAtOrDefault( _choice ) is not { } choice ) return;
		Mount?.Sounds?.PlayFlat( "uin_main_nav" );
		choice.Pick();
	}

	internal void Click()
	{
		if ( _debugOpen )
		{
			ClickDebug( Mouse.Position );
			return;
		}
		if ( Under( Mouse.Position ) is not { } pointed ) return;
		_choice = pointed;
		Pick();
	}

	static Rect PlaceOf( int choice, float unit ) => new( (MenuLeft - 14) * unit, (MenuTop + choice * MenuStep) * unit, MenuWidth * unit, MenuStep * unit );

	int? Under( Vector2 mouse )
	{
		for ( int i = 0; i < Choices.Length; i++ ) if ( PlaceOf( i, Screen.Height / ScreenHeight ).IsInside( mouse ) ) return i;
		return null;
	}

	void Turn( MenuPage page )
	{
		if ( page == MenuPage.Closed )
		{
			CloseMenu();
			return;
		}
		if ( !IsMenuOpen )
		{
			// Whatever is held already doesn't count
			_agrees = true;
			Mount?.Sounds?.PlayFlat( "uin_main_pause" );
		}
		_page = page;
		// Nobody should end their game by accident
		_choice = page == MenuPage.Main ? 0 : 1;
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

	/// <summary>Time goes on as soon as somebody joins.</summary>
	void KeepTime()
	{
		bool stops = (IsMenuOpen || IsInLobby && Phase != RoundPhase.Off) && IsAlone;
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
		if ( IsMenuOpen || _debugOpen || IsInLobby ) Input.Suppressed = true;
	}

	void ReleaseKeys()
	{
		if ( IsMenuOpen || _debugOpen || IsInLobby ) Input.Suppressed = false;
	}

	/// <summary>Everything from the first round again, on the host.</summary>
	void StartOver()
	{
		CloseMenu();
		if ( !Networking.IsHost ) return;
		foreach ( var player in Alive( Scene ) ) PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		if ( Alive( Scene ).Any() )
		{
			Begin();
			GoBack();
			return;
		}
		// Starts as soon as there's someone to play
		ClearHorde();
		Phase = RoundPhase.Over;
		_wait = 0;
	}

	/// <summary>Everyone goes back to where they were when it started.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void GoBack()
	{
		if ( Current is not { _start: { } start, Me: { } me } ) return;
		me.WorldPosition = start;
		me.GameObject.Transform.ClearInterpolation();
		if ( me.Body.IsValid() ) me.Body.Velocity = Vector3.Zero;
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
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.6f ) );
		Picture( hud, mount, "lui_leftshadow", new Rect( 0, 0, 560 * unit, Screen.Height ), Color.Black );
		float left = MenuLeft * unit;
		Write( hud, mount, _page switch { MenuPage.Restart => "RESTART LEVEL", MenuPage.End => Networking.IsHost ? "END GAME" : "LEAVE GAME", _ => "ZOMBIES" }, left, MenuTitle * unit, 56 * unit, Color.White, 0 );
		Write( hud, mount, _page switch
		{
			MenuPage.Restart => "Start again from the first round?",
			MenuPage.End => Networking.IsHost ? "End the game for everyone?" : "Leave this game?",
			_ => $"{HordeName} - Round {Round}"
		}, left, (MenuTitle + 42) * unit, 24 * unit, Pale, 0 );
		var choices = Choices;
		for ( int i = 0; i < choices.Length; i++ )
		{
			var place = PlaceOf( i, unit );
			bool chosen = i == _choice;
			if ( chosen ) Picture( hud, mount, "menu_button_backing_highlight", place, Orange.WithAlpha( 0.35f ) );
			Write( hud, mount, choices[i].Text, left, place.Center.y, MenuText * unit, chosen ? Orange : Color.White, 0 );
		}
		Write( hud, mount, IsAlone ? "The game is paused" : "The game goes on while this is open", left, Screen.Height - 60 * unit, 20 * unit, Pale.WithAlpha( 0.7f ), 0 );
	}
}

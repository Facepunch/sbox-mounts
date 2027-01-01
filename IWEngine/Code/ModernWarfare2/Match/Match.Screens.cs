namespace IWEngine.ModernWarfare2;

// All of the game's own screens, in the lobby and during a match. They lie on top of each other, and the way back leads to the one below
public sealed partial class Match
{
	/// <summary>Those from <see cref="Groups"/> on are lists that open over a part of the one below.</summary>
	enum Page { Lobby, Maps, Options, People, Settings, Pause, Team, Strike, Choose, Classes, Edit, Streaks, Challenges, Tasks, Barracks, Card, Titles, Emblems, Groups, Guns, Extras, Camos, Gear, Specials, Perk, Rename, Reset, Buy, End, Again, TaskGuns }

	/// <param name="Number">What it's about, like which class or which list of guns.</param>
	/// <param name="Choice">What is pointed at.</param>
	readonly record struct Layer( Page Page, int Number, int Choice, float Top );

	/// <summary>Something to pick.</summary>
	/// <param name="Id">What it stands for, by the game's name.</param>
	/// <param name="Works">It can be picked, and isn't grey.</param>
	/// <param name="Locked">The player hasn't come far enough.</param>
	/// <param name="More">It leads to another screen.</param>
	/// <param name="Line">There's a line above it.</param>
	/// <param name="Has">It's what the player has now.</param>
	sealed record MenuRow( string Text, Action Pick, string Value = null, string About = null, string Id = null, bool Works = true, bool Locked = false, bool New = false, bool More = false, bool Line = false, bool Has = false );

	const string MoveSound = "mouse_over", PickSound = "mouse_click", BackSound = "mouse_click";
	/// <summary>By the game's own menus: rows start here, are this high, and end where the words do.</summary>
	const float RowsTop = 28, RowStep = 20, RowsWide = 216;
	const int LongestName = 20;

	readonly List<Layer> _layers = [];
	int _way, _side;
	bool _agrees = true;
	Vector2 _mouse;
	GameObject _screen;
	readonly Game.Overlay _overlay = new();
	string _newName = "";
	NameEntry _entry;
	MenuRow[] _rows;
	(Layer, RealTimeSince) _rowsOf;

	bool HasMenu => _layers.Count > 0;
	bool IsMenuOpen => HasMenu && !IsInLobby;
	Layer Top => HasMenu ? _layers[^1] : default;
	bool IsAt( Page page ) => HasMenu && Top.Page == page;
	bool IsTyping => IsAt( Page.Rename );
	static bool IsPopup( Page page ) => page >= Page.Groups;

	/// <summary>What the one on top has to pick from. It takes a while to find out, so not every time that someone asks.</summary>
	MenuRow[] Rows
	{
		get
		{
			if ( _rows is not null && _rowsOf.Item1 == Top with { Choice = 0 } && _rowsOf.Item2 < 0.25f ) return _rows;
			_rowsOf = (Top with { Choice = 0 }, 0);
			return _rows = HasMenu ? RowsOf( Top ) : [];
		}
	}

	MenuRow[] RowsOf( Layer layer ) => layer.Page switch
	{
		Page.Lobby => LobbyRows,
		Page.Maps => MapRows,
		Page.Options => OptionRows,
		Page.People => PeopleRows,
		Page.Settings => SettingRows,
		Page.Pause => PauseRows,
		Page.Team => TeamRows,
		Page.Choose => ChooseRows,
		Page.Classes => ClassRows,
		Page.Edit => EditRows,
		Page.Streaks => StreakRows,
		Page.Challenges => ChallengeRows,
		Page.Tasks => TaskRows( layer.Number ),
		Page.Barracks => BarracksRows,
		Page.Card => CardRows,
		Page.Titles => TitleRows,
		Page.Emblems => EmblemRows,
		Page.Buy => [new( Words( "MENU_YES", "Yes" ), () => { Career.Buy( Streak.All[layer.Number].Id ); Career.Toggle( Streak.All[layer.Number].Id ); Back(); }, Works: Career.Tokens > 0 ), new( Words( "MENU_NO", "No" ), Back )],
		Page.End => [new( Words( "MENU_YES", "Yes" ), EndMatch ), new( Words( "MENU_NO", "No" ), Back )],
		Page.Again => [new( Words( "MENU_YES", "Yes" ), AgreeAgain ), new( Words( "MENU_NO", "No" ), () => BackTo( Page.Barracks ) )],
		Page.TaskGuns => TaskGunRows( layer.Number ),
		Page.Rename => [new( Words( "MENU_OK", "OK" ), KeepName )],
		Page.Strike => [],
		_ => KitRows( layer )
	};

	/// <summary>Open a screen on top of the others.</summary>
	/// <param name="top">For lists, how far down they start.</param>
	void Go( Page page, int number = 0, int choice = 0, float top = RowsTop )
	{
		if ( !HasMenu && !IsInLobby )
		{
			Mount?.Sounds?.PlayFlat( PickSound );
			if ( !_screen.IsValid() ) _screen = MenuScreen.Open( Scene, Click, Scroll );
		}
		_layers.Add( new( page, number, choice, top ) );
		// Whatever is held already doesn't count
		(_agrees, _mouse, _rows) = (true, Mouse.Position, null);
	}

	void Back()
	{
		if ( !HasMenu ) return;
		_entry?.Delete( true );
		(_entry, _rows) = (null, null);
		if ( _layers.Count == 1 )
		{
			if ( IsInLobby ) LeaveLobby();
			else CloseMenu();
			return;
		}
		_layers.RemoveAt( _layers.Count - 1 );
	}

	void BackTo( Page page )
	{
		while ( _layers.Count > 1 && Top.Page != page ) Back();
	}

	void CloseMenu()
	{
		_entry?.Delete( true );
		_entry = null;
		_layers.Clear();
		_rows = null;
		_wantsSwap = false;
		if ( _screen.IsValid() ) _screen.Destroy();
		_screen = null;
		Input.Suppressed = false;
		KeepTime();
	}

	/// <summary>Goes before everything else that looks at the keys, except for the lobby.</summary>
	void ReadMenu()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		_showsBoard = false;
		if ( !IsInLobby && (!ClassicHud || Phase == MatchPhase.Off) )
		{
			if ( IsMenuOpen ) CloseMenu();
			return;
		}
		bool covered = _overlay.IsOpen || _overlay.IsPauseMenuOpen;
		if ( Input.EscapePressed && !covered )
		{
			Input.EscapePressed = false;
			if ( !HasMenu ) Go( Page.Pause );
			else
			{
				Mount?.Sounds?.PlayFlat( BackSound );
				if ( IsInLobby && Networking.IsHost && LobbyCount >= 0 ) LobbyCount = -1;
				else Back();
			}
		}
		_showsBoard = !IsMenuOpen && !IsInLobby && Input.Down( BoardKey );
		// Before Sandbox's own scoreboard sees it
		Input.SetAction( BoardKey, false );
		if ( IsAt( Page.Strike ) && !CanAimStrike ) CloseMenu();
		if ( HasMenu && !covered && !IsAt( Page.Strike ) ) Navigate();
		KeepTime();
		HoldKeys();
	}

	void Navigate()
	{
		bool enter = Input.Keyboard.Down( "ENTER" ), agrees = enter || !IsTyping && Input.Down( "Jump" ), picks = agrees && !_agrees;
		_agrees = agrees;
		if ( IsTyping )
		{
			if ( picks ) KeepName();
			return;
		}
		// Holding a key back makes it count as pressed again, so this keeps track by itself
		int way = (Input.Down( "Backward" ) || Input.Keyboard.Down( "DOWN" ) ? 1 : 0) - (Input.Down( "Forward" ) || Input.Keyboard.Down( "UP" ) ? 1 : 0), side = (Input.Down( "Right" ) || Input.Keyboard.Down( "RIGHT" ) ? 1 : 0) - (Input.Down( "Left" ) || Input.Keyboard.Down( "LEFT" ) ? 1 : 0);
		int step = way == _way ? 0 : way * Columns, turn = side == _side || Columns < 2 ? 0 : side, count = Rows.Length;
		(_way, _side) = (way, side);
		if ( count > 0 && step + turn != 0 ) Point( Columns > 1 ? Math.Clamp( Top.Choice + step + turn, 0, count - 1 ) : (Top.Choice + step + count) % count );
		if ( Mouse.Position != _mouse )
		{
			_mouse = Mouse.Position;
			if ( Under( _mouse ) is { } pointed ) Point( pointed );
		}
		if ( picks ) PickRow();
	}

	void Point( int choice )
	{
		if ( choice == Top.Choice ) return;
		_layers[^1] = Top with { Choice = choice };
		Mount?.Sounds?.PlayFlat( MoveSound );
	}

	void PickRow()
	{
		if ( Rows.ElementAtOrDefault( Top.Choice ) is not { Works: true } row ) return;
		Mount?.Sounds?.PlayFlat( PickSound );
		row.Pick?.Invoke();
		_rows = null;
	}

	/// <summary>The wheel moves through what doesn't fit on the screen.</summary>
	internal void Scroll( float by )
	{
		if ( HasMenu && Rows.Length > Fitting ) Point( Math.Clamp( Top.Choice + (by > 0 ? 1 : -1) * Columns, 0, Rows.Length - 1 ) );
	}

	internal void Click()
	{
		if ( IsGunMenuOpen ) ClickGuns();
		else if ( IsAt( Page.Strike ) ) PickStrike( Mouse.Position );
		else if ( Under( Mouse.Position ) is { } pointed )
		{
			Point( pointed );
			PickRow();
		}
		else if ( HasMenu && BackPlace.IsInside( Mouse.Position ) || HasMenu && IsPopup( Top.Page ) && !PanelOf( Top ).IsInside( Mouse.Position ) )
		{
			Mount?.Sounds?.PlayFlat( BackSound );
			Back();
		}
	}

	// Where things are. The game's screen is as high as this one, and things stick to one of its sides

	static Rect AtLeft( float x, float y, float wide, float high ) => new( x * Unit, y * Unit, wide * Unit, high * Unit );
	static Rect AtRight( float x, float y, float wide, float high ) => new( Screen.Width + x * Unit, y * Unit, wide * Unit, high * Unit );
	static Rect AtMiddle( float x, float y, float wide, float high ) => new( Screen.Width / 2 + x * Unit, y * Unit, wide * Unit, high * Unit );
	static Rect BackPlace => AtLeft( 0, 460, RowsWide, RowStep );

	/// <summary>Titles and emblems lie next to each other.</summary>
	int Columns => HasMenu ? Top.Page switch { Page.Titles => 3, Page.Emblems => 8, _ => 1 } : 1;
	/// <summary>How many there's room for at once.</summary>
	int Fitting => Top.Page switch { Page.Titles => 3 * 9, Page.Emblems => 8 * 6, _ => IsPopup( Top.Page ) ? 12 : 21 };
	/// <summary>The first one that can be seen. The rest moves along with what is pointed at.</summary>
	int FirstOf( Layer layer, int count )
	{
		int fits = Fitting, across = Columns;
		return count <= fits ? 0 : Math.Clamp( (layer.Choice / across - fits / across / 2) * across, 0, (count - fits + across - 1) / across * across );
	}

	/// <summary>Where one of the rows is, or nothing while it's out of sight.</summary>
	Rect? PlaceOf( Layer layer, int row, int count )
	{
		int at = row - FirstOf( layer, count ), across = Columns;
		if ( at < 0 || at >= Fitting ) return null;
		return layer.Page switch
		{
			Page.Titles => AtLeft( 238 + at % across * 168, RowsTop + 8 + at / across * 40, 160, 32 ),
			Page.Emblems => AtLeft( 238 + at % across * 60, RowsTop + 8 + at / across * 60, 52, 52 ),
			Page.Tasks => AtLeft( 0, RowsTop + at * 20, RowsWide, 20 ),
			Page.End or Page.Again or Page.Buy or Page.Rename => AtMiddle( -120, layer.Page == Page.Rename ? 252 : 262 + at * RowStep, 240, RowStep ),
			_ when IsPopup( layer.Page ) => AtLeft( 0, TopOf( layer, count ) + 24 + at * RowStep, RowsWide, RowStep ),
			_ => AtLeft( 0, RowsTop + at * RowStep, RowsWide, RowStep )
		};
	}

	/// <summary>Lists start where they were opened, unless they'd go over the edge.</summary>
	static float TopOf( Layer layer, int count ) => MathF.Min( layer.Top, 452 - PopupHigh( layer, count ) );
	static float PopupHigh( Layer layer, int count ) => Math.Max( 28 + Math.Min( count, 12 ) * RowStep + 4, layer.Page is Page.Perk or Page.Guns or Page.Gear or Page.Extras or Page.Specials ? 188 : 148 );
	Rect PanelOf( Layer layer ) => layer.Page is Page.End or Page.Again or Page.Buy or Page.Rename ? AtMiddle( -200, 150, 400, 170 )
		: RowsOf( layer ).Length is var count ? new Rect( 0, TopOf( layer, count ) * Unit, Screen.Width, PopupHigh( layer, count ) * Unit ) : default;

	int? Under( Vector2 mouse )
	{
		var rows = Rows;
		for ( int i = 0; i < rows.Length; i++ ) if ( PlaceOf( Top, i, rows.Length )?.IsInside( mouse ) == true ) return i;
		return null;
	}

	/// <summary>It came with the level that the player has now.</summary>
	static bool IsNew( string what ) => what is not null && !EverythingOpen && Career.Level > 1 && Ranks.LevelFor( what ) == Career.Level;

	// Typing

	void Ask( string text )
	{
		_newName = text;
		var screen = IsInLobby ? _lobby.Panel : _screen.IsValid() ? _screen.GetComponent<MenuScreen>()?.Panel : null;
		if ( screen is null ) return;
		_entry = new NameEntry { Typed = Type, Erased = Erase };
		screen.AddChild( _entry );
		_entry.Focus();
	}

	void Type( char sign )
	{
		if ( _newName.Length < LongestName && !char.IsControl( sign ) ) _newName += sign;
	}

	void Erase()
	{
		if ( _newName.Length > 0 ) _newName = _newName[..^1];
	}

	void KeepName()
	{
		Career.SetName( _kitNumber, _newName.Trim() );
		Career.Save( true );
		Back();
	}
}

/// <summary>Takes what is typed for the name of a class. It's drawn with the rest of the screen.</summary>
sealed class NameEntry : Sandbox.UI.Panel
{
	public Action<char> Typed;
	public Action Erased;

	public NameEntry() => AcceptsFocus = true;

	public override void OnKeyTyped( char k ) => Typed?.Invoke( k );
	public override void OnButtonTyped( Sandbox.UI.ButtonEvent e )
	{
		if ( e.Button == "backspace" ) Erased?.Invoke();
	}
}

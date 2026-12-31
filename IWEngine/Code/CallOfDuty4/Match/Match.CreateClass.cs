using Sandbox.UI;

namespace IWEngine.CallOfDuty4;

// The game's own screens to choose a class and to create one, with the lists that open on top of each other
public sealed partial class Match
{
	enum KitPage { Choose, Slots, Edit, Tiers, Tier }
	enum KitList { Groups, Guns, Extras, Camos, Pistols, Grenades, PerkOne, PerkTwo, PerkThree, Templates, Sure, Rename }

	/// <summary>A list on top of the screen.</summary>
	/// <param name="Second">It's for the second weapon.</param>
	/// <param name="Number">Which group of guns or which template it's about.</param>
	/// <param name="Under">What was pointed at below it.</param>
	readonly record struct KitLayer( KitList List, bool Second, int Number, int Under );

	/// <param name="Id">What it stands for, by the game's name.</param>
	/// <param name="Works">It can be picked, and isn't grey.</param>
	/// <param name="Locked">The player hasn't come far enough.</param>
	sealed record KitButton( Rect Place, string Text, Action Pick, string Id = null, bool Works = true, bool Locked = false, bool New = false, bool Empty = false );

	const int LongestName = 20;
	const float KitRowHigh = 18, KitRowStep = 20, KitButtonHigh = 22, KitButtonStep = 24;

	KitPage _kitPage;
	int _kitNumber;
	string _newName = "";
	NameEntry _entry;
	readonly List<KitLayer> _layers = [];

	/// <summary>In the order that the game lists them.</summary>
	static (string Title, string[] Guns)[] GunGroups =>
	[
		(Words( "MPUI_ASSAULT_RIFLES", "Assault Rifles" ), ["m16", "ak47", "m4", "g3", "g36c", "m14", "mp44"]), (Words( "MPUI_SUB_MACHINE_GUNS", "Sub Machine Guns" ), ["mp5", "skorpion", "uzi", "ak74u", "p90"]),
		(Words( "MPUI_LIGHT_MACHINE_GUNS", "Light Machine Guns" ), ["saw", "rpd", "m60e4"]), (Words( "MPUI_SHOTGUNS", "Shotguns" ), ["winchester1200", "m1014"]), (Words( "MPUI_SNIPER_RIFLES", "Sniper Rifles" ), ["m40a3", "m21", "dragunov", "remington700", "barrett"])
	];

	KitLayer? TopLayer => _layers.Count > 0 ? _layers[^1] : null;
	bool IsTyping => TopLayer is { List: KitList.Rename } && (IsInLobby ? _lobbyPage == LobbyPage.Kit : _page == MenuPage.Kit);
	/// <summary>The class that's being changed.</summary>
	Kit EditedKit => Career.ClassOf( _kitNumber ).Allowed();
	int KitChoice
	{
		get => IsInLobby ? _lobbyChoice : _choice;
		set { if ( IsInLobby ) _lobbyChoice = value; else _choice = value; }
	}

	/// <summary>The game's screen is as high as this one. Things stick to its left or right side.</summary>
	static Rect AtLeft( float x, float y, float wide, float high ) => new( x * Unit, y * Unit, wide * Unit, high * Unit );
	static Rect AtRight( float x, float y, float wide, float high ) => new( Screen.Width + x * Unit, y * Unit, wide * Unit, high * Unit );

	static string[] StatsOf( string id ) => Mount?.TableOf( "mp/statstable.csv" )?.FirstOrDefault( x => x.Length > 7 && x[4] == id );
	static string[] ExtraRowOf( string id ) => Mount?.TableOf( "mp/attachmenttable.csv" )?.FirstOrDefault( x => x.Length > 7 && x[4] == id );
	static string CellWords( string[] row, int at ) => row is not null && at < row.Length && row[at].Trim() is { Length: > 0 } name ? Words( name ) : "";

	/// <summary>Where a list is: its top, how high it is, and where its rows start.</summary>
	static (float Top, float High, string Title) PlaceOf( KitLayer layer, Kit kit )
	{
		float below = layer.Second ? KitButtonStep : 0;
		var gun = layer.Second ? kit.Side : kit.Gun;
		return layer.List switch
		{
			KitList.Groups => (56 + below, 108, null),
			KitList.Guns => (80 + below, 148, GunGroups[layer.Number].Title),
			KitList.Extras => ((Kit.Pistols.Contains( gun ) ? 104 : 104 + below), 148, TitleOfGun( gun )),
			KitList.Camos => (128, 168, TitleOfExtra( layer.Second ? kit.SideExtra : kit.Extra )),
			KitList.Pistols => (80, 148, null),
			KitList.Grenades => (104, 128, null),
			KitList.PerkOne => (138, 148, null),
			KitList.PerkTwo => (162, 148, null),
			KitList.PerkThree => (186, 168, null),
			_ => (244, 108, null)
		};
	}

	static Rect PanelOf( KitLayer layer, Kit kit ) => layer.List == KitList.Rename ? new Rect( Screen.Width / 2 - 142 * Unit, Screen.Height / 2 - 42 * Unit, 284 * Unit, 84 * Unit )
		: PlaceOf( layer, kit ) is var (top, high, _) ? AtLeft( 0, top, 224, high ) : default;

	KitButton[] KitButtons => TopLayer is { } layer ? ButtonsOf( layer ) : PageButtons;

	KitButton[] PageButtons
	{
		get
		{
			if ( _kitPage is KitPage.Tiers or KitPage.Tier ) return TaskButtons;
			var back = new KitButton( AtLeft( 8, 454, 60, 20 ), Words( "MENU_BACK", "Back" ), LeaveKit );
			static Rect row( float y ) => AtLeft( 0, y, 220, KitButtonHigh );
			bool own = IsClassOpen( GameClasses );
			if ( _kitPage == KitPage.Slots )
				return [.. Enumerable.Range( 0, Career.OwnClasses ).Select( x => new KitButton( AtLeft( 4, 274 + x * KitRowStep, 212, KitRowHigh ), ClassTitle( GameClasses + x ), () => OpenKit( KitPage.Edit, x ) ) ), back];
			if ( _kitPage == KitPage.Choose )
				return
				[
					.. Enumerable.Range( 0, GameClasses ).Select( x => new KitButton( row( 58 + x * KitButtonStep ), ClassTitle( x ), () => TakeClass( x ), null, IsClassOpen( x ), !IsClassOpen( x ), IsNew( LockOfClass( x ) ) ) ),
					.. Enumerable.Range( 0, own ? Career.OwnClasses : 0 ).Select( x => new KitButton( row( 226 + x * KitButtonStep ), ClassTitle( GameClasses + x ), () => TakeClass( GameClasses + x ) ) ),
					new( row( own ? 226 + Career.OwnClasses * KitButtonStep + 8 : 226 ), Words( "MPUI_CREATE_A_CLASS", "Create a Class" ), () => OpenKit( KitPage.Slots ), null, own, !own, IsNew( Ranks.ClassFeature ) ), back
				];

			var kit = EditedKit;
			bool taken = Kit.TakesPerk( kit.Extra ) || Kit.TakesPerk( kit.SideExtra ), two = kit.Two == Perks.Overkill;
			var guns = GunGroups.SelectMany( x => x.Guns ).ToArray();
			KitButton perk( int slot, float y, KitList list, string has ) => new( row( y ), Words( $"MPUI_PERK_{slot}", $"Perk {slot}" ), () => Open( list ), null, slot != 1 || !taken, false, Perks.All.Any( x => x.Slot == slot && IsNew( Perks.LockOf( x.Id ) ) ), has == Kit.None && !(slot == 1 && taken) );
			return
			[
				new( row( 34 ), Words( "MPUI_PRIMARY_WEAPON1", "Primary Weapon" ), () => Open( KitList.Groups ), null, true, false, guns.Any( IsNew ) ),
				new( row( 58 ), two ? Words( "MPUI_SECONDARY_WEAPON", "Secondary Weapon" ) : Words( "MPUI_SIDE_ARM1", "Side Arm" ), () => Open( two ? KitList.Groups : KitList.Pistols, two ), null, true, false, (two ? guns : Kit.Pistols).Any( IsNew ) ),
				new( row( 82 ), Words( "MPUI_SPECIAL_GRENADE", "Special Grenade" ), () => Open( KitList.Grenades ) ),
				perk( 1, 116, KitList.PerkOne, kit.One ), perk( 2, 140, KitList.PerkTwo, kit.Two ), perk( 3, 164, KitList.PerkThree, kit.Three ),
				new( row( 198 ), Words( "MENU_RENAME", "Rename" ), () => Open( KitList.Rename ) ), new( row( 222 ), Words( "MENU_RESET_TO_DEFAULT", "Reset to Default" ), () => Open( KitList.Templates ) ), back
			];
		}
	}

	/// <summary>It came with the level that the player has now.</summary>
	static bool IsNew( string what ) => what is not null && !EverythingOpen && Career.Level > 1 && Ranks.LevelFor( what ) == Career.Level;

	KitButton[] ButtonsOf( KitLayer layer )
	{
		var kit = EditedKit;
		bool second = layer.Second;
		float top = PlaceOf( layer, kit ).Top + 6;
		KitButton row( int at, string text, Action pick, string id = null, bool works = true, bool locked = false, bool fresh = false ) => new( AtLeft( 4, top + at * KitRowStep, 216, KitRowHigh ), text, pick, id, works, locked, fresh );
		KitButton perk( int at, string id, KitPart part )
		{
			bool open = Career.IsOpen( Perks.LockOf( id ) );
			return row( at, TitleOfPerk( id ), () => Take( With( EditedKit, part, id ) ), id, open && (!HasPerks || !IsBanned( id )) && !(id == Perks.Specials && kit.Special.StartsWith( "smoke" )), !open, IsNew( Perks.LockOf( id ) ) );
		}
		KitButton[] perks( KitPart part ) => Perks.All.Where( x => x.Works && x.Slot == part - KitPart.One + 1 ).Select( ( x, i ) => perk( i, x.Id, part ) ).ToArray();
		var gun = second ? kit.Side : kit.Gun;
		return layer.List switch
		{
			KitList.Groups => GunGroups.Select( ( x, i ) => row( i, x.Title, () => Open( KitList.Guns, second, i ), null, true, false, x.Guns.Any( IsNew ) ) ).ToArray(),
			KitList.Guns => GunGroups[layer.Number].Guns.Select( ( x, i ) => row( i, TitleOfGun( x ), () => TakeGun( x, second ), x, Career.IsOpen( x ) && x != (second ? kit.Gun : kit.Side), !Career.IsOpen( x ), IsNew( x ) ) ).ToArray(),
			KitList.Pistols => Kit.Pistols.Select( ( x, i ) => row( i, TitleOfGun( x ), () => TakeGun( x, true ), x, Career.IsOpen( x ), !Career.IsOpen( x ), IsNew( x ) ) ).ToArray(),
			KitList.Extras => Kit.ExtrasOf( gun ).Select( ( x, i ) => row( i, TitleOfExtra( x ), () => TakeExtra( x, second ), x, Career.IsOpen( gun, x ), !Career.IsOpen( gun, x ) ) ).ToArray(),
			KitList.Camos => Camo.For( gun ).Select( ( x, i ) => row( i, x.Title, () => Take( second ? EditedKit with { SideCamo = x.Number } : EditedKit with { Camo = x.Number } ), x.Id, Career.IsOpen( gun, x.Id ), !Career.IsOpen( gun, x.Id ) ) ).ToArray(),
			KitList.Grenades => Kit.Grenades.Select( ( x, i ) => row( i, TitleOfGun( x ), () => Take( With( EditedKit, KitPart.Special, x ) ), x, !(x.StartsWith( "smoke" ) && kit.One == Perks.Specials) ) ).ToArray(),
			KitList.PerkOne => perks( KitPart.One ),
			KitList.PerkTwo => perks( KitPart.Two ),
			KitList.PerkThree => perks( KitPart.Three ),
			KitList.Templates => new[] { ("ASSAULT", "Assault"), ("SPECOPS", "Spec Ops"), ("HEAVYGUNNER", "Heavy Gunner"), ("DEMOLITIONS", "Demolitions"), ("SNIPER", "Sniper") }.Select( ( x, i ) => row( i, Words( $"CLASS_DEFAULT_{x.Item1}", $"Default {x.Item2}" ), () => Open( KitList.Sure, false, i ) ) ).ToArray(),
			KitList.Sure => [row( 3, Words( "MPUI_YES", "Yes" ), () =>
			{
				Career.SetName( _kitNumber, null );
				Take( Kit.Standard( layer.Number ).Allowed() );
			} ), row( 4, Words( "MPUI_NO", "No" ), CloseLayer )],
			_ => [new( new Rect( Screen.Width / 2 - 140 * Unit, Screen.Height / 2 + 22 * Unit, 280 * Unit, KitRowHigh * Unit ), Words( "MENU_OK", "OK" ), KeepName )]
		};
	}

	/// <summary>What's in a class already, to point at it first.</summary>
	static string PickedIn( KitLayer layer, Kit kit ) => layer.List switch
	{
		KitList.Guns or KitList.Pistols => layer.Second || layer.List == KitList.Pistols ? kit.Side : kit.Gun,
		KitList.Extras => layer.Second ? kit.SideExtra : kit.Extra,
		KitList.Camos => Camo.Get( layer.Second ? kit.SideCamo : kit.Camo )?.Id,
		KitList.Grenades => kit.Special,
		KitList.PerkOne => kit.One,
		KitList.PerkTwo => kit.Two,
		KitList.PerkThree => kit.Three,
		_ => null
	};

	void Open( KitList list, bool second = false, int number = 0 )
	{
		var layer = new KitLayer( list, second, number, KitChoice );
		_layers.Add( layer );
		var kit = EditedKit;
		KitChoice = list switch
		{
			KitList.Groups => Math.Max( 0, Array.FindIndex( GunGroups, x => x.Guns.Contains( second ? kit.Side : kit.Gun ) ) ),
			KitList.Sure => 1,
			_ => Math.Max( 0, Array.FindIndex( ButtonsOf( layer ), x => x.Id is not null && x.Id == PickedIn( layer, kit ) ) )
		};
		if ( list != KitList.Rename ) return;
		_newName = ClassTitle( GameClasses + _kitNumber );
		var screen = IsInLobby ? _lobby.Panel : _screen.IsValid() ? _screen.GetComponent<MenuScreen>()?.Panel : null;
		if ( screen is null ) return;
		_entry = new NameEntry { Typed = Type, Erased = Erase };
		screen.AddChild( _entry );
		_entry.Focus();
	}

	void CloseLayer()
	{
		if ( TopLayer is not { } layer ) return;
		_layers.RemoveAt( _layers.Count - 1 );
		KitChoice = layer.Under;
		_entry?.Delete( true );
		_entry = null;
	}

	/// <summary>Back to the screen below all lists.</summary>
	void CloseLayers()
	{
		while ( _layers.Count > 0 ) CloseLayer();
	}

	void Take( Kit kit )
	{
		Change( kit.Checked() );
		CloseLayers();
	}

	void TakeGun( string gun, bool second )
	{
		Change( With( EditedKit, second ? KitPart.Side : KitPart.Gun, gun ) );
		if ( Kit.ExtrasOf( gun ).Length > 1 ) Open( KitList.Extras, second );
		else TakeExtra( Kit.None, second );
	}

	void TakeExtra( string extra, bool second )
	{
		Change( With( EditedKit, second ? KitPart.SideExtra : KitPart.Extra, extra ) );
		if ( Camo.For( second ? EditedKit.Side : EditedKit.Gun ).Length > 1 ) Open( KitList.Camos, second );
		else CloseLayers();
	}

	void Type( char sign )
	{
		if ( _newName.Length < LongestName && !char.IsControl( sign ) ) _newName += sign;
	}

	void Erase()
	{
		if ( _newName.Length > 0 ) _newName = _newName[..^1];
	}

	/// <summary>All keys but one are letters while a name is typed.</summary>
	void ReadTyping( ref bool agrees )
	{
		bool done = Input.Keyboard.Down( "ENTER" ), picks = done && !agrees;
		agrees = done;
		if ( picks ) KeepName();
	}

	void KeepName()
	{
		Career.SetName( _kitNumber, _newName.Trim() );
		Career.Save( true );
		CloseLayer();
	}

	/// <summary>Whatever isn't on the list closes it.</summary>
	/// <returns>Whether there was one to close.</returns>
	bool ClickBeside( Vector2 mouse )
	{
		if ( TopLayer is not { } layer ) return false;
		if ( PanelOf( layer, EditedKit ).IsInside( mouse ) ) return true;
		Mount?.Sounds?.PlayFlat( PickSound );
		CloseLayer();
		return true;
	}

	int? KitUnder( Vector2 mouse ) => Array.FindIndex( KitButtons, x => x.Place.IsInside( mouse ) ) is >= 0 and var found ? found : null;

	void OpenKit( KitPage page, int number = 0, int? choice = null )
	{
		CloseLayers();
		(_kitPage, _kitNumber) = (page, number);
		int at = choice ?? (page == KitPage.Choose ? OpenClass : 0);
		if ( IsInLobby )
		{
			Show( LobbyPage.Kit, at );
			return;
		}
		Turn( MenuPage.Kit );
		_choice = at;
	}

	void LeaveKit()
	{
		if ( _layers.Count > 0 ) CloseLayer();
		else if ( _kitPage == KitPage.Edit ) OpenKit( KitPage.Slots, 0, _kitNumber );
		else if ( _kitPage == KitPage.Tier ) OpenKit( KitPage.Tiers, 0, _tier - 1 );
		else if ( IsInLobby ) Show( LobbyPage.Main );
		else Turn( MenuPage.Main );
	}
}

/// <summary>Takes what is typed for the name of a class. It's drawn with the rest of the screen.</summary>
sealed class NameEntry : Panel
{
	public Action<char> Typed;
	public Action Erased;

	public NameEntry() => AcceptsFocus = true;

	public override void OnKeyTyped( char k ) => Typed?.Invoke( k );
	public override void OnButtonTyped( ButtonEvent e )
	{
		if ( e.Button == "backspace" ) Erased?.Invoke();
	}
}

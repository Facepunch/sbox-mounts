using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// The classes that everyone can start as: the game's own five, and those that players put together by themselves
public sealed partial class Match
{
	enum KitPart { Gun, Extra, Side, SideExtra, Gear, Special, One, Two, Three, Death }

	[ConVar( "mw2.my_class", ConVarFlags.Saved, Help = "The class you start as: 0 to 4 for the game's own, and 5 and above for yours." )]
	public static int MyClass { get; set; }

	[Title( "Perks" ), Group( "Modern Warfare 2" ), Order( -4 )]
	[ConVar( "mw2.perks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, classes come with their perks." )]
	public static bool HasPerks { get; set; } = true;

	[Title( "Deathstreaks" ), Group( "Modern Warfare 2" ), Order( -4 )]
	[ConVar( "mw2.deathstreaks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Those who die several times in a row get the help that's in their class: Copycat, Painkiller, Martyrdom or Final Stand." )]
	public static bool HasDeathstreaks { get; set; } = true;

	[Title( "Everything Unlocked" ), Group( "Modern Warfare 2" ), Order( -4 )]
	[ConVar( "mw2.unlock_everything", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Everyone can use every weapon, attachment, perk and killstreak, whatever their level is. Levels go on as always." )]
	public static bool EverythingOpen { get; set; }

	/// <summary>What is left of a class with the host's rules.</summary>
	static Kit Permitted( Kit kit ) => HasPerks ? kit : (kit with { One = Kit.None, Two = Kit.None, Three = Kit.None, Pros = Kit.None }).Checked();

	/// <summary>How many classes the game has by itself.</summary>
	const int GameClasses = 5;
	/// <summary>Which of the own ones is being changed.</summary>
	int _kitNumber;

	static string ClassTitle( int number ) => number < GameClasses ? Words( $"CLASS_CLASS{number + 1}", $"Class {number + 1}" ) : Career.NameOf( number - GameClasses ) ?? Words( $"CLASS_SLOT{number - GameClasses + 1}", $"Custom Class {number - GameClasses + 1}" );
	static string LockOfClass( int number ) => number switch { 3 => "sniper", 4 => "demolitions", >= GameClasses => Ranks.ClassFeature, _ => null };
	static bool IsClassOpen( int number ) => LockOfClass( number ) is not { } feature || Career.IsOpen( feature );

	/// <summary>The class that this player starts as, which is the first one while the one they want can't be had yet.</summary>
	static int OpenClass => Math.Clamp( MyClass, 0, GameClasses + Career.OwnClasses - 1 ) is var number && IsClassOpen( number ) ? number : 0;
	static Kit KitAt( int number ) => number < GameClasses ? Kit.Standard( number ).WithPros() : Career.ClassOf( number - GameClasses ).Allowed();
	static Kit MyKit => KitAt( OpenClass );
	Kit EditedKit => KitAt( GameClasses + _kitNumber );

	/// <summary>The colours that someone's gun came with.</summary>
	internal int CamoOf( Guid who, string gun ) => Kits.TryGetValue( who, out var text ) && Kit.Read( text ) is var kit && kit.MainGun == gun ? kit.Camo : 0;

	static string[] StatsOf( string id ) => Mount?.TableOf( "mp/statstable.csv" )?.FirstOrDefault( x => x.Length > 7 && x[4] == id );
	static string[] ExtraRowOf( string id ) => Mount?.TableOf( "mp/attachmenttable.csv" )?.FirstOrDefault( x => x.Length > 7 && x[4] == id );
	static string CellWords( string[] row, int at ) => row is not null && at < row.Length && row[at].Trim() is { Length: > 0 } name ? Words( name ) : "";

	static string TitleOfGun( string gun ) => CellWords( StatsOf( gun ), 3 ) is { Length: > 0 } title ? title : Mount?.GetGun( $"{gun}_mp" )?.Title ?? gun;
	static string PictureOfGun( string gun ) => StatsOf( gun )?[6];
	static string TitleOfExtra( string extra ) => extra switch
	{
		null or Kit.None => Words( "MPUI_NONE", "None" ),
		_ when extra.Contains( '_' ) && ExtraRowOf( extra ) is null => string.Join( " + ", extra.Split( '_' ).Select( TitleOfExtra ) ),
		_ => CellWords( ExtraRowOf( extra ), 3 ) is { Length: > 0 } title ? title : Camo.All.FirstOrDefault( x => x.Id == extra )?.Title ?? extra
	};
	static string PictureOfExtra( string extra ) => extra == Kit.None ? null : ExtraRowOf( extra )?[6];
	static string TitleOfPerk( string perk ) => Perks.Get( perk )?.Title ?? Words( "MPUI_NONE", "None" );

	static Kit With( Kit kit, KitPart part, string value ) => (part switch
	{
		KitPart.Gun => kit with { Gun = value, Extra = Kit.None, Camo = 0 },
		KitPart.Extra => kit with { Extra = value },
		KitPart.Side => kit with { Side = value, SideExtra = Kit.None },
		KitPart.SideExtra => kit with { SideExtra = value },
		KitPart.Gear => kit with { Gear = value },
		KitPart.Special => kit with { Special = value },
		KitPart.One => kit with { One = value },
		KitPart.Two => kit with { Two = value },
		KitPart.Three => kit with { Three = value },
		_ => kit with { Death = value }
	}).WithPros().Checked();

	/// <summary>Nobody changes in the middle of a life. What they pick waits for the next one.</summary>
	void TellLater()
	{
		if ( IsInLobby || Phase != MatchPhase.Play || Me is null || ActiveText( MyKit ) == Kits.GetValueOrDefault( MyId ) ) return;
		_messages.RemoveAll( x => x.Text == LaterText );
		_messages.Add( (LaterText, MenuGold, 0) );
	}

	const string LaterText = "Your class changes the next time you spawn";
	/// <summary>A class as the host keeps it while someone lives with it, but for the deathstreak.</summary>
	static string ActiveText( Kit kit ) => (Permitted( kit ) with { Death = Kit.None }).Text;

	void TakeClass( int number )
	{
		(MyClass, _nextTell) = (number, 0);
		if ( _wantsSwap && CanSwap )
		{
			(_wantsSwap, _sinceSwap) = (false, 0);
			CloseMenu();
			SwapSoon();
			return;
		}
		TellLater();
		if ( IsInLobby ) Back();
		else CloseMenu();
	}

	void Change( Kit kit )
	{
		Career.SetClass( _kitNumber, kit );
		Career.Save( true );
		(_nextTell, _rows) = (0, null);
	}

	void Take( Kit kit )
	{
		Change( kit.Checked() );
		BackTo( Page.Edit );
	}

	// What there is to pick from

	MenuRow[] ChooseRows =>
	[
		.. Enumerable.Range( 0, GameClasses + (IsClassOpen( GameClasses ) ? Career.OwnClasses : 0) ).Select( x => new MenuRow( ClassTitle( x ), () => TakeClass( x ), Works: IsClassOpen( x ), Locked: !IsClassOpen( x ), New: IsNew( LockOfClass( x ) ), Line: x == GameClasses, Has: x == OpenClass, Value: x == OpenClass ? "*" : null ) ),
		CreateRow
	];

	MenuRow CreateRow => new( Words( "MENU_CREATE_A_CLASS_CAPS", "CREATE A CLASS" ), () => Go( Page.Classes, 0, Math.Clamp( MyClass - GameClasses, 0, Career.OwnClasses - 1 ) ), About: IsClassOpen( GameClasses ) ? null : Career.Missing( Ranks.ClassFeature ), Works: IsClassOpen( GameClasses ), Locked: !IsClassOpen( GameClasses ), New: IsNew( Ranks.ClassFeature ), Line: true, More: true );

	MenuRow[] ClassRows => Enumerable.Range( 0, Career.OwnClasses ).Select( x => new MenuRow( ClassTitle( GameClasses + x ), () =>
	{
		_kitNumber = x;
		Go( Page.Edit, x );
	}, More: true ) ).ToArray();

	MenuRow[] EditRows
	{
		get
		{
			var kit = EditedKit;
			MenuRow open( string text, string otherwise, Page page, int number, int row, bool fresh, bool line = false ) => new( Words( text, otherwise ), () => OpenList( page, number, RowsTop + row * RowStep ), New: fresh, Line: line, More: true );
			bool isNew( PerkSlot slot ) => Perks.In( slot ).Any( x => IsNew( x.Id ) );
			return
			[
				open( "MENU_PRIMARY_CAPS", "PRIMARY", Page.Groups, 0, 0, Kit.Guns.Any( IsNew ) ),
				open( "MENU_SECONDARY_CAPS", "SECONDARY", Page.Groups, 1, 1, Kit.Sides.Any( IsNew ) ) with { Works = kit.One != Perks.OneManArmy },
				open( "MENU_EQUIPMENT_CAPS", "EQUIPMENT", Page.Gear, 0, 2, isNew( PerkSlot.Gear ), true ),
				open( "MENU_SPECIAL_GRENADE_CAPS", "SPECIAL GRENADE", Page.Specials, 0, 3, false ),
				open( "MENU_PERK1_CAPS", "PERK 1", Page.Perk, (int)PerkSlot.One, 4, isNew( PerkSlot.One ), true ),
				open( "MENU_PERK2_CAPS", "PERK 2", Page.Perk, (int)PerkSlot.Two, 5, isNew( PerkSlot.Two ) ),
				open( "MENU_PERK3_CAPS", "PERK 3", Page.Perk, (int)PerkSlot.Three, 6, isNew( PerkSlot.Three ) ),
				open( "MENU_DEATHSTREAK_CAPS", "DEATHSTREAK", Page.Perk, (int)PerkSlot.Death, 7, isNew( PerkSlot.Death ) ),
				new( Words( "MENU_RENAME_CAPS", "RENAME" ), () =>
				{
					Go( Page.Rename );
					Ask( ClassTitle( GameClasses + _kitNumber ) );
				}, Line: true ),
				open( "MENU_RESET_CLASS_CAPS", "RESET CLASS", Page.Reset, 0, 9, false )
			];
		}
	}

	/// <summary>In the order of the game's lists.</summary>
	static (string Class, string Title)[] GroupsOf( bool second ) => second
		? [("weapon_machine_pistol", Words( "MPUI_MACHINE_PISTOLS", "Machine Pistols" )), ("weapon_shotgun", Words( "MENU_SHOTGUNS_CAPS", "Shotguns" )), ("weapon_pistol", Words( "MPUI_HANDGUNS", "Handguns" )), ("weapon_projectile", "Launchers")]
		: [("weapon_assault", Words( "MPUI_ASSAULT_RIFLES", "Assault Rifles" )), ("weapon_smg", Words( "MENU_SMGS_CAPS", "Sub Machine Guns" )), ("weapon_lmg", Words( "MPUI_LIGHT_MACHINE_GUNS", "Light Machine Guns" )), ("weapon_sniper", Words( "MENU_SNIPER_RIFLES_CAPS", "Sniper Rifles" )), ("weapon_riot", Words( "MENU_RIOT_SHIELD_CAPS", "Riot Shield" ))];
	static string[] GunsOf( bool second, int group ) => GroupsOf( second )[group].Class is var kind ? (second ? Kit.Sides : Kit.Guns).Where( x => StatsOf( x )?[2] == kind ).OrderBy( x => Ranks.LevelFor( x ) ).ToArray() : [];

	/// <summary>What Bling is good for: the second one isn't there before the first.</summary>
	static bool TakesTwo( Kit kit, bool second ) => kit.One == Perks.Bling && (!second || kit.Pros.Contains( Perks.SecondBling ));

	const int SecondSide = 10;

	void OpenList( Page page, int number, float top )
	{
		var layer = new Layer( page, number, 0, top );
		Go( page, number, Math.Max( 0, Array.FindIndex( KitRows( layer ), x => x.Has ) ), top );
	}

	/// <param name="layer">For guns and what goes on them, 10 and above are for the second weapon.</param>
	MenuRow[] KitRows( Layer layer )
	{
		var kit = EditedKit;
		bool second = layer.Number >= SecondSide;
		var gun = second ? kit.Side : kit.Gun;
		MenuRow perk( Perk x, KitPart part, string now ) => Career.IsOpen( x.Id ) is var open ? new( x.Title, () => Take( With( EditedKit, part, x.Id ) ), Id: x.Id, Works: open, Locked: !open, New: IsNew( x.Id ), Has: x.Id == now ) : null;
		switch ( layer.Page )
		{
			case Page.Groups:
				second = layer.Number == 1;
				return GroupsOf( second ).Select( ( x, i ) => (x.Title, Guns: GunsOf( second, i ), i) ).Where( x => x.Guns.Length > 0 ).Select( x => new MenuRow( x.Title.ToUpperInvariant(), () =>
				{
					if ( x.Guns.Length == 1 ) TakeGun( x.Guns[0], second );
					else OpenList( Page.Guns, (second ? SecondSide : 0) + x.i, Top.Top );
				}, New: x.Guns.Any( IsNew ), Has: x.Guns.Contains( second ? kit.Side : kit.Gun ) ) ).ToArray();
			case Page.Guns:
				return GunsOf( second, layer.Number % SecondSide ).Select( x => new MenuRow( TitleOfGun( x ), () => TakeGun( x, second ), Id: x, Works: Career.IsOpen( x ), Locked: !Career.IsOpen( x ), New: IsNew( x ), Has: x == gun ) ).ToArray();
			case Page.Extras:
				// The last number is whether it's the second one
				var has = Kit.ExtraList( second ? kit.SideExtra : kit.Extra );
				var other = layer.Number % 2 == 1 ? has.FirstOrDefault() ?? Kit.None : Kit.None;
				return (layer.Number % 2 == 1 ? Kit.ExtrasWith( gun, other ) : Kit.ExtrasOf( gun )).Select( x => new MenuRow( TitleOfExtra( x ), () => TakeExtra( x, second, other ), Id: x, Works: Career.IsOpen( gun, x ), Locked: !Career.IsOpen( gun, x ), Has: x == (has.FirstOrDefault( y => y != other ) ?? Kit.None) ) ).ToArray();
			case Page.Camos:
				return Camo.For( gun ).Select( x => new MenuRow( x.Title, () => Take( EditedKit with { Camo = x.Number } ), Id: x.Id, Works: x.Number == 0 || Career.IsOpen( gun, x.Id ), Locked: x.Number > 0 && !Career.IsOpen( gun, x.Id ), Has: x.Number == kit.Camo ) ).ToArray();
			case Page.Gear:
				return Perks.In( PerkSlot.Gear ).OrderBy( x => Ranks.LevelFor( x.Id ) ).Select( x => perk( x, KitPart.Gear, kit.Gear ) ).ToArray();
			case Page.Specials:
				return Kit.Grenades.Select( x => new MenuRow( TitleOfGun( x ), () => Take( With( EditedKit, KitPart.Special, x ) ), Id: x, Has: x == kit.Special ) ).ToArray();
			case Page.Perk:
				var slot = (PerkSlot)layer.Number;
				var (part, now) = slot switch { PerkSlot.One => (KitPart.One, kit.One), PerkSlot.Two => (KitPart.Two, kit.Two), PerkSlot.Three => (KitPart.Three, kit.Three), _ => (KitPart.Death, kit.Death) };
				return Perks.In( slot ).Select( x => perk( x, part, now ) ).ToArray();
			case Page.Reset:
				return Enumerable.Range( 0, GameClasses ).Select( x => new MenuRow( ClassTitle( x ), () =>
				{
					Career.SetName( _kitNumber, null );
					Take( Kit.Standard( x ).Allowed() );
				} ) ).ToArray();
			default: return [];
		}
	}

	void TakeGun( string gun, bool second )
	{
		if ( gun != (second ? EditedKit.Side : EditedKit.Gun) ) Change( With( EditedKit, second ? KitPart.Side : KitPart.Gun, gun ) );
		if ( Kit.ExtrasOf( gun ).Length > 1 ) OpenList( Page.Extras, second ? SecondSide : 0, Top.Top );
		else AskCamo( second );
	}

	/// <param name="other">What's on it already.</param>
	void TakeExtra( string extra, bool second, string other )
	{
		var part = second ? KitPart.SideExtra : KitPart.Extra;
		bool isFirst = other == Kit.None && Top.Number % 2 == 0;
		if ( !isFirst ) Change( With( EditedKit, part, Kit.Join( other, extra ) ) );
		else
		{
			// The second one stays if it goes along with the first
			var rest = Kit.ExtraList( second ? EditedKit.SideExtra : EditedKit.Extra ).Skip( 1 ).FirstOrDefault( x => x != extra );
			Change( With( EditedKit, part, extra ) );
			if ( extra != Kit.None && TakesTwo( EditedKit, second ) && Kit.ExtrasWith( second ? EditedKit.Side : EditedKit.Gun, extra ).Length > 1 )
			{
				OpenList( Page.Extras, (second ? SecondSide : 0) + 1, Top.Top );
				if ( Array.FindIndex( Rows, x => x.Id == rest ) is >= 0 and var at ) Point( at );
				return;
			}
		}
		AskCamo( second );
	}

	void AskCamo( bool second )
	{
		if ( !second && Camo.For( EditedKit.Gun ).Length > 1 ) OpenList( Page.Camos, 0, Top.Top );
		else BackTo( Page.Edit );
	}

	string TitleOfList( Layer layer ) => layer.Page switch
	{
		Page.Groups => layer.Number == 1 ? Words( "MENU_SECONDARY_CAPS", "SECONDARY" ) : Words( "MENU_PRIMARY_CAPS", "PRIMARY" ),
		Page.Guns => GroupsOf( layer.Number >= SecondSide )[layer.Number % SecondSide].Title.ToUpperInvariant(),
		Page.Extras => Words( "MENU_ATTACHMENTS_CAPS", "ATTACHMENTS" ),
		Page.Camos => Words( "MENU_CAMO_CAPS", "CAMOUFLAGE" ),
		Page.Gear => Words( "MENU_EQUIPMENT_CAPS", "EQUIPMENT" ),
		Page.Specials => Words( "MENU_SPECIAL_GRENADE_CAPS", "SPECIAL GRENADE" ),
		Page.Perk => (PerkSlot)layer.Number == PerkSlot.Death ? Words( "MENU_DEATHSTREAK_CAPS", "DEATHSTREAK" ) : Words( $"MENU_PERK{layer.Number}_CAPS", $"PERK {layer.Number}" ),
		Page.Reset => Words( "MENU_RESET_CLASS_CAPS", "RESET CLASS" ),
		Page.TaskGuns => GroupsOf( layer.Number >= SecondSide )[layer.Number % SecondSide].Title.ToUpperInvariant(),
		_ => ""
	};

	// How it looks

	/// <summary>Next to a list: what is pointed at, and what it does.</summary>
	void DrawListSide( Painter hud, GameMount mount, Layer layer, Rect panel, MenuRow row )
	{
		float unit = Unit, top = panel.Top, left = MathF.Max( RowsWide + 12, 320 * Screen.Width / Screen.Height / 640f * 480 * 0.76f ) * unit, right = left + 214 * unit;
		var kit = EditedKit;
		bool second = layer.Number >= SecondSide;
		void about( Painter hud, string title, string icon, string text, float x, float wide, Color color )
		{
			WriteBig( hud, mount, title, x, top + 10 * unit, TextSize * unit, color, 0 );
			PictureIn( hud, icon, new Rect( x, top + 22 * unit, 64 * unit, 64 * unit ), color );
			Paragraph( hud, mount, text, x, top + 98 * unit, wide, SmallSize * unit, Dim );
		}
		switch ( layer.Page )
		{
			case Page.Guns when row.Id is { } gun:
				var stats = StatsOf( gun );
				WriteBig( hud, mount, TitleOfGun( gun ), left, top + 10 * unit, TextSize * unit, Color.White, 0 );
				PictureIn( hud, PictureOfGun( gun ), new Rect( left, top + 20 * unit, 200 * unit, 100 * unit ), Color.White.WithAlpha( row.Locked ? 0.4f : 1 ) );
				Paragraph( hud, mount, row.Locked ? Career.Missing( gun ) : CellWords( stats, 7 ), left, top + 132 * unit, 200 * unit, SmallSize * unit, row.Locked ? MenuGold : Dim );
				DrawStats( hud, mount, stats, right, top + 28 * unit );
				break;
			case Page.Extras or Page.Camos when row.Id is { } extra:
				var on = second ? kit.Side : kit.Gun;
				var camo = layer.Page == Page.Camos ? Camo.All.FirstOrDefault( x => x.Id == extra ) : null;
				about( hud, row.Text, camo is null ? PictureOfExtra( extra ) : camo.Number > 0 ? camo.Icon : null, row.Locked ? Career.Missing( on, extra ) : camo is null ? CellWords( ExtraRowOf( extra ), 7 ) : camo.About, left, 200 * unit, Color.White );
				PictureIn( hud, PictureOfGun( on ), new Rect( right, top + 20 * unit, 200 * unit, 100 * unit ), Color.White );
				break;
			case Page.Specials when row.Id is { } special:
				about( hud, row.Text, PictureOfGun( special ), CellWords( StatsOf( special ), 7 ), left, 200 * unit, Color.White );
				break;
			case Page.Gear or Page.Perk when Perks.Get( row.Id ) is { } perk:
				about( hud, perk.Title, perk.Icon, row.Locked ? Career.Missing( perk.Id ) : perk.About, left, 196 * unit, Color.White.WithAlpha( row.Locked ? 0.5f : 1 ) );
				if ( perk.Id == Perks.OneManArmy ) Paragraph( hud, mount, Words( "MPUI_REPLACES_SECONDARY", "Replaces the secondary weapon." ), left, top + 146 * unit, 196 * unit, SmallSize * unit, MenuRed );
				if ( Perks.Get( perk.Pro ) is not { } pro ) break;
				for ( int i = 0; i < 3; i++ ) Picture( hud, "summary_arrow", new Rect( right + (-78 + i * 16) * unit, top + 22 * unit, 16 * unit, 64 * unit ), Color.White.WithAlpha( 0.15f + i * 0.1f ) );
				bool open = Career.IsOpen( pro.Id );
				about( hud, perk.ProTitle is { Length: > 0 } title ? title : pro.Title, pro.Icon, open ? pro.About : $"{pro.About}\n{Career.Missing( pro.Id )}", right, 200 * unit, Color.White.WithAlpha( open ? 1 : 0.5f ) );
				if ( !open ) Picture( hud, "specialty_locked", new Rect( right + 56 * unit, top + 26 * unit, 40 * unit, 20 * unit ), Color.White );
				break;
			case Page.TaskGuns when row.Id is { } what:
				PictureIn( hud, PictureOfGun( what ), new Rect( left, top + 20 * unit, 200 * unit, 100 * unit ), Color.White );
				break;
			case Page.Reset: DrawKitCard( hud, mount, Kit.Standard( layer.Choice ), left, top + 22 * unit ); break;
		}
	}

	static void DrawStats( Painter hud, GameMount mount, string[] stats, float x, float y )
	{
		if ( stats is not { Length: > 26 } ) return;
		float unit = Unit;
		var names = new[] { ("MPUI_ACCURACY", "Accuracy"), ("MPUI_DAMAGE", "Damage"), ("MPUI_RANGE", "Range"), ("MPUI_FIRE_RATE", "Fire Rate"), ("MPUI_MOBILITY", "Mobility") };
		for ( int i = 0; i < names.Length; i++ )
		{
			float at = y + i * 24 * unit;
			Write( hud, mount, Words( names[i].Item1, names[i].Item2 ), x, at, SmallSize * unit, Dim, 0 );
			Shade( hud, new Rect( x, at + 9 * unit, 150 * unit, 5 * unit ), Color.White.WithAlpha( 0.12f ) );
			Shade( hud, new Rect( x, at + 9 * unit, 150 * unit * Math.Clamp( stats[22 + i].ToInt() / 100f, 0, 1 ), 5 * unit ), Color.White.WithAlpha( 0.8f ) );
		}
	}

	/// <summary>Everything in a class, along the right side of the screen.</summary>
	void DrawKitSide( Painter hud, GameMount mount, int number, MenuRow row )
	{
		float unit = Unit;
		if ( number >= GameClasses + Career.OwnClasses || !IsClassOpen( number ) )
		{
			Paragraph( hud, mount, row?.About ?? Career.Missing( LockOfClass( number ) ), Screen.Width - 268 * unit, 60 * unit, 256 * unit, SmallSize * unit, MenuGold );
			return;
		}
		var kit = KitAt( number );
		var strip = AtRight( -272, 28, 272, 20 );
		Shade( hud, strip, Color.White.WithAlpha( 0.25f ) );
		WriteBig( hud, mount, ClassTitle( number ), strip.Left + 4 * unit, strip.Center.y, TextSize * unit, Color.White, 0 );
		bool alone = kit.One == Perks.OneManArmy;
		DrawGunCard( hud, mount, 48, kit.Gun, kit.Extra, Camo.Get( kit.Camo ) );
		if ( alone ) DrawGunCard( hud, mount, 148, null, Kit.None, null, Perks.Get( Perks.OneManArmy ) );
		else DrawGunCard( hud, mount, 148, kit.Side, kit.SideExtra, null );

		Shade( hud, AtRight( -272, 248, 272, 20 ), Color.Black.WithAlpha( 0.35f ) );
		PictureIn( hud, Perks.Get( kit.Gear )?.Icon, AtRight( -268, 248, 20, 20 ), Color.White );
		Write( hud, mount, Fit( mount, TitleOfPerk( kit.Gear ), SmallSize * unit, 106 * unit ), Screen.Width - 244 * unit, 258 * unit, SmallSize * unit, Color.White, 0 );
		PictureIn( hud, PictureOfGun( kit.Special ), AtRight( -136, 248, 20, 20 ), Color.White );
		Write( hud, mount, Fit( mount, $"{TitleOfGun( kit.Special )}{(kit.Special.StartsWith( "smoke" ) ? "" : " x2")}", SmallSize * unit, 112 * unit ), Screen.Width - 112 * unit, 258 * unit, SmallSize * unit, Color.White, 0 );
		float y = 268;
		foreach ( var id in new[] { kit.One, kit.Two, kit.Three, kit.Death } )
		{
			var room = AtRight( -272, y, 272, 36 );
			Shade( hud, room, Color.White.WithAlpha( 0.1f ) );
			Shade( hud, new Rect( room.Left, room.Top, room.Width, unit ), Color.Black.WithAlpha( 0.5f ) );
			if ( Perks.Get( id ) is { } perk )
			{
				bool isPro = perk.Pro is { } more && kit.Pros.Split( '+' ).Contains( more );
				PictureIn( hud, isPro ? Perks.Get( perk.Pro )?.Icon : perk.Icon, AtRight( -268, y + 1, 34, 34 ), Color.White );
				Write( hud, mount, isPro && perk.ProTitle is { Length: > 0 } title ? title : perk.Title, Screen.Width - 228 * unit, (y + 10) * unit, TextSize * unit, Color.White, 0 );
				Write( hud, mount, Fit( mount, perk.About, 13 * unit, 222 * unit ), Screen.Width - 228 * unit, (y + 25) * unit, 13 * unit, Dim, 0 );
			}
			y += 36;
		}
		if ( !IsInLobby ) Write( hud, mount, "Changes count from the next time you spawn", Screen.Width - 6 * unit, 470 * unit, SmallSize * unit, Dim, 1 );
	}

	static void DrawGunCard( Painter hud, GameMount mount, float y, string gun, string extra, Camo camo, Perk instead = null )
	{
		float unit = Unit;
		Shade( hud, AtRight( -272, y, 272, 100 ), Color.White.WithAlpha( 0.1f ) );
		Shade( hud, AtRight( -272, y, 272, 18 ), Color.Black.WithAlpha( 0.35f ) );
		WriteBig( hud, mount, instead?.Title ?? TitleOfGun( gun ), Screen.Width - 268 * unit, (y + 9) * unit, TextSize * unit, Color.White, 0 );
		PictureIn( hud, instead?.Icon ?? PictureOfGun( gun ), AtRight( -200, y + 14, 196, 84 ), Color.White );
		if ( camo is { Number: > 0 } ) PictureIn( hud, camo.Icon, AtRight( -268, y + 20, 36, 36 ), Color.White );
		var extras = Kit.ExtraList( extra );
		for ( int i = 0; i < extras.Length; i++ ) PictureIn( hud, PictureOfExtra( extras[i] ), AtRight( -268 + i * 42, y + 58, 38, 38 ), Color.White );
	}

	/// <summary>A class in a few lines.</summary>
	static void DrawKitCard( Painter hud, GameMount mount, Kit kit, float x, float y )
	{
		float unit = Unit;
		string with( string gun, string extra ) => extra == Kit.None ? TitleOfGun( gun ) : $"{TitleOfGun( gun )}, {TitleOfExtra( extra )}";
		foreach ( var text in new[] { with( kit.Gun, kit.Extra ), with( kit.Side, kit.SideExtra ), $"{TitleOfPerk( kit.Gear )}, {TitleOfGun( kit.Special )}", TitleOfPerk( kit.One ), TitleOfPerk( kit.Two ), TitleOfPerk( kit.Three ) } )
		{
			Write( hud, mount, text, x, y, TextSize * unit, Dim, 0 );
			y += 19 * unit;
		}
	}
}

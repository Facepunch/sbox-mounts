using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// How the game's own screens for classes look, by the measures of its menus
public sealed partial class Match
{
	const float KitText = 19, KitSmall = 18, KitLarge = 22;
	/// <summary>How long the fog behind the menus takes to go around, and how wide the picture of it is.</summary>
	const float FogTime = 60, FogWide = 1708, BackWide = 854;

	static Color KitGrey => new( 0.69f, 0.69f, 0.69f );
	static Color KitFaint => new( 0.5f, 0.5f, 0.5f, 0.5f );
	static Color KitGold => new( 1, 0.8f, 0.4f );
	static Color KitBand => new( 0.9f, 0.9f, 0.95f, 0.18f );

	void DrawKitScreen( Painter hud, GameMount mount, int choice )
	{
		float unit = Unit;
		if ( IsInLobby ) DrawFog( hud );
		else Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( _kitPage == KitPage.Choose ? 0.4f : 0.75f ) );
		DrawBands( hud, mount, _kitPage switch { KitPage.Choose => Words( "MPUI_CHOOSE_CLASS_CAP", "CHOOSE CLASS" ), KitPage.Tiers or KitPage.Tier => Words( "MENU_RANK_AND_CHALLENGES_CAP", "RANK & CHALLENGES" ), _ => Words( "MPUI_CREATE_A_CLASS_CAP", "CREATE A CLASS" ) } );
		if ( _kitPage is KitPage.Tiers or KitPage.Tier )
		{
			DrawTasks( hud, mount, choice );
			return;
		}
		DrawLevel( hud, mount, Screen.Width - 354 * unit, 396 * unit, 278 * unit );

		if ( !IsInLobby ) Write( hud, mount, "Changes count from the next time you spawn", Screen.Width / 2, 464 * unit, 15 * unit, KitGrey, 0.5f );
		var top = TopLayer;
		var buttons = PageButtons;
		int under = _layers.Count > 0 ? _layers[0].Under : choice;
		if ( _kitPage == KitPage.Slots ) DrawPanel( hud, mount, AtLeft( 0, 268, 220, 108 ), Words( "MPUI_YOUR_CLASSES", "Your Custom Classes" ), 220 );
		else if ( _kitPage == KitPage.Choose )
		{
			DrawHeading( hud, mount, Words( "MPUI_DEFAULT_CLASSES", "Default Classes" ), 41 );
			if ( IsClassOpen( GameClasses ) ) DrawHeading( hud, mount, Words( "MPUI_CUSTOM_CLASSES", "Custom Classes" ), 209 );
		}
		for ( int i = 0; i < buttons.Length; i++ ) DrawKitButton( hud, mount, buttons[i], i == under, _kitPage == KitPage.Slots && i < Career.OwnClasses, i == buttons.Length - 1 );

		int number = _kitPage switch { KitPage.Edit => GameClasses + _kitNumber, KitPage.Slots => GameClasses + Math.Min( choice, Career.OwnClasses - 1 ), _ => Math.Min( choice, GameClasses + (IsClassOpen( GameClasses ) ? Career.OwnClasses : 0) - 1 ) };
		if ( IsClassOpen( number ) ) DrawCard( hud, mount, KitAt( number ), ClassTitle( number ) );
		else Paragraph( hud, mount, Career.Missing( LockOfClass( number ) ), Screen.Width - 340 * unit, 70 * unit, 250 * unit, KitSmall * unit, KitGold );

		var pointed = top is { } open ? ButtonsOf( open ).ElementAtOrDefault( choice )?.Id : null;
		if ( _kitPage == KitPage.Edit ) DrawAttributes( hud, mount, top, pointed );
		for ( int i = 0; i < _layers.Count; i++ ) DrawLayer( hud, mount, _layers[i], i == _layers.Count - 1 ? choice : _layers[i + 1].Under );
	}

	/// <summary>The clouds that drift behind the menus of the game.</summary>
	static void DrawFog( Painter hud )
	{
		float high = Screen.Height, wide = MathF.Max( Screen.Width, BackWide * Unit ), fog = wide * FogWide / BackWide;
		Shade( hud, new Rect( 0, 0, Screen.Width, high ), Color.Black );
		Picture( hud, "animbg_blur_back", new Rect( 0, 0, wide, high ), Color.White );
		Picture( hud, "animbg_blur_fogscroll", new Rect( -RealTime.Now % FogTime / FogTime * wide, 0, fog, high ), Color.White );
		Picture( hud, "animbg_blur_front", new Rect( 0, 0, wide, high ), Color.White );
	}

	static void DrawHeading( Painter hud, GameMount mount, string text, float y )
	{
		Picture( hud, "line_horizontal", AtLeft( 0, y, 240, 0.5f ), Color.White.WithAlpha( 0.85f ) );
		Picture( hud, "line_horizontal", AtLeft( 20, y + 1, 200, 10 ), new Color( 0.4f, 0.6f, 1, 0.8f ) );
		Picture( hud, "line_horizontal", AtLeft( 0, y + 12, 240, 0.5f ), Color.White.WithAlpha( 0.85f ) );
		Write( hud, mount, text, 120 * Unit, (y + 5) * Unit, KitLarge * Unit, Color.White.WithAlpha( 0.8f ), 0.5f );
	}

	/// <param name="row">It's in a list, where rows are lower.</param>
	static void DrawKitButton( Painter hud, GameMount mount, KitButton button, bool pointed, bool row, bool plain = false )
	{
		float unit = Unit;
		var place = button.Place;
		bool works = button.Works;
		if ( plain )
		{
			Write( hud, mount, button.Text, place.Left + 4 * unit, place.Center.y, KitSmall * unit, pointed ? KitGold : Color.White, 0 );
			return;
		}
		float end = (row ? 4.5f : 5.5f) * unit;
		var (body, tip) = (new Rect( place.Left, place.Top, place.Width - end, place.Height ), new Rect( place.Right - end, place.Top, end, place.Height ));
		void back( Painter hud, Color color )
		{
			Picture( hud, "gradient_fadein", body, color );
			Picture( hud, "button_highlight_end", tip, color );
		}
		back( hud, button.Empty ? new Color( 0.5f, 0.15f, 0, 0.5f ) : new Color( 0.9f, 0.9f, 1, 0.07f ) );
		if ( pointed ) back( hud, new Color( 0.9f, 0.95f, 1, row ? 0.25f : 0.35f ) );
		Write( hud, mount, button.Text, place.Right - (row ? 6 : 10) * unit, place.Center.y, KitText * unit, works ? pointed ? Color.White : KitGrey : KitFaint, 1 );
		var mark = row ? new Rect( place.Left, place.Top, 36 * unit, 18 * unit ) : new Rect( place.Right, place.Top + 2 * unit, 44 * unit, 22 * unit );
		if ( button.Locked ) Picture( hud, "specialty_locked", mark, Color.White );
		else if ( button.New ) Picture( hud, "specialty_new", mark, Color.White );
	}

	static void Frame( Painter hud, Rect rect, Color inside )
	{
		Shade( hud, rect.Grow( 2 * Unit ), new Color( 0.4f, 0.4f, 0.42f ) );
		Shade( hud, rect, inside );
	}

	/// <summary>What rows are on, with a title above it if there is one.</summary>
	static void DrawPanel( Painter hud, GameMount mount, Rect panel, string title, float wide, bool right = false )
	{
		float unit = Unit;
		Frame( hud, panel, new Color( 0.2f, 0.2f, 0.22f ) );
		if ( title is null ) return;
		var strip = new Rect( panel.Left, panel.Top - 20 * unit, wide * unit, 20 * unit );
		Frame( hud, strip, new Color( 0.15f, 0.15f, 0.17f ) );
		Shade( hud, new Rect( panel.Left, panel.Top - unit, wide * unit, 2 * unit ), new Color( 0.4f, 0.4f, 0.42f ) );
		Write( hud, mount, title, panel.Left + (wide - 24) * unit, strip.Center.y, KitSmall * unit, KitGrey, 1 );
		Picture( hud, right ? "hitech_arrow_right" : "hitech_arrow_down", new Rect( panel.Left + 202 * unit, panel.Top - 14 * unit, 16 * unit, 8 * unit ), right ? new Color( 0.55f, 0.95f, 0.55f, 0.7f ) : KitBand.WithAlpha( 0.4f ) );
	}

	void DrawLayer( Painter hud, GameMount mount, KitLayer layer, int choice )
	{
		float unit = Unit;
		var kit = EditedKit;
		var (top, high, title) = PlaceOf( layer, kit );
		var buttons = ButtonsOf( layer );
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.28f ) );
		if ( layer.List == KitList.Rename )
		{
			var box = PanelOf( layer, kit );
			Frame( hud, box, new Color( 0.2f, 0.2f, 0.22f ) );
			Write( hud, mount, Words( "MPUI_RENAME_CLASS", "Rename Class" ), box.Center.x, box.Top + 14 * unit, KitLarge * unit, KitGrey, 0.5f );
			Shade( hud, new Rect( box.Center.x - 104 * unit, box.Top + 33 * unit, 208 * unit, 20 * unit ), Color.Black.WithAlpha( 0.4f ) );
			Write( hud, mount, _newName + (RealTime.Now % 1 < 0.5f ? "_" : ""), box.Center.x - 100 * unit, box.Top + 43 * unit, KitSmall * unit, Color.White.WithAlpha( 0.9f ), 0 );
			DrawKitButton( hud, mount, buttons[0], true, true );
			return;
		}
		bool shows = layer.List is not (KitList.Groups or KitList.Templates or KitList.Sure);
		if ( shows )
		{
			var side = AtLeft( 222, top, 280, high );
			Frame( hud, side, new Color( 0.2f, 0.2f, 0.23f ) );
			Picture( hud, "line_horizontal", side, new Color( 0.9f, 0.9f, 0.95f, 0.5f ) );
			Picture( hud, "gradient_bottom", AtLeft( 232, top + 32, 256, 48 ), Color.White.WithAlpha( 0.3f ) );
			if ( buttons.ElementAtOrDefault( choice ) is { Id: { } id } pointed )
			{
				var (name, about, icon, place) = SightOf( layer, kit, id, top, pointed );
				Picture( hud, icon, place, layer.List is KitList.Camos or KitList.PerkOne or KitList.PerkTwo or KitList.PerkThree ? Color.White.WithAlpha( 0.75f ) : Color.White );
				if ( pointed.Locked ) Picture( hud, "specialty_locked", AtLeft( 232, top + 2, 36, 18 ), Color.White );
				float line = layer.List is KitList.PerkOne or KitList.PerkTwo or KitList.PerkThree or KitList.Extras or KitList.Camos ? top + 70 : layer.List == KitList.Grenades ? top + 46 : top + 70;
				Write( hud, mount, name, 236 * unit, line * unit, KitLarge * unit, KitGold, 0 );
				Paragraph( hud, mount, about, 236 * unit, (line + 22) * unit, 256 * unit, KitSmall * unit, pointed.Works ? KitGrey : KitGold );
			}
		}
		DrawPanel( hud, mount, AtLeft( 0, top, shows ? 222 : 224, high ), title, 222, layer.List is KitList.Extras or KitList.Camos );
		if ( layer.List == KitList.Sure ) Paragraph( hud, mount, Words( "MENU_CUSTOM_CLASS_RESET_WARNING", "This will reset the class." ), 6 * unit, (top + 14) * unit, 212 * unit, KitSmall * unit, KitGrey );
		for ( int i = 0; i < buttons.Length; i++ ) DrawKitButton( hud, mount, buttons[i], i == choice, true );
	}

	/// <summary>The name, the words and the picture of something on a list.</summary>
	static (string Name, string About, string Icon, Rect Place) SightOf( KitLayer layer, Kit kit, string id, float top, KitButton button )
	{
		var gun = layer.Second ? kit.Side : kit.Gun;
		switch ( layer.List )
		{
			case KitList.Guns or KitList.Pistols:
				var icon = PictureOfGun( id );
				return (TitleOfGun( id ), CellWords( StatsOf( id ), button.Locked ? 10 : 7 ), icon, IsWide( icon ) ? AtLeft( 298, top - 4, 180, 90 ) : AtLeft( 364, top - 10, 90, 90 ));
			case KitList.Extras:
				return (TitleOfExtra( id ), button.Locked ? Career.Missing( gun, id ) : CellWords( ExtraRowOf( id ), 7 ), PictureOfExtra( id ), AtLeft( 408, top + 8, 64, 64 ));
			case KitList.Camos:
				var camo = Camo.All.FirstOrDefault( x => x.Id == id );
				return (camo?.Title, !button.Locked ? camo?.About ?? "" : id == Camo.Golden ? camo?.Missing ?? "" : Career.Missing( gun, id ), camo?.Number > 0 ? camo.Icon : null, AtLeft( 417, top + 9, 64, 64 ));
			case KitList.Grenades:
				return (TitleOfGun( id ), CellWords( StatsOf( id ), button.Works ? 7 : 10 ), PictureOfGun( id ), AtLeft( 404, top - 4, 64, 64 ));
			default:
				var row = StatsOf( Perks.LockOf( id ) );
				return (TitleOfPerk( id ), button.Locked && id != Perks.Specials ? CellWords( row, 10 ) : button.Works || button.Locked ? CellWords( row, 7 ) : CellWords( row, 10 ), Perks.Get( id )?.Icon, AtLeft( 414, top, 64, 64 ));
		}
	}

	/// <summary>How good the weapon is, or the one that's pointed at.</summary>
	static void DrawAttributes( Painter hud, GameMount mount, KitLayer? layer, string pointed, Kit kit )
	{
		float unit = Unit;
		var (gun, extra) = layer is { Second: true, List: not KitList.Pistols } ? (kit.Side, kit.SideExtra) : (kit.Gun, kit.Extra);
		if ( layer is { List: KitList.Guns } && pointed is not null ) (gun, extra) = (pointed, Kit.None);
		else if ( layer is { List: KitList.Extras, Second: var second } && pointed is not null && !Kit.Pistols.Contains( second ? kit.Side : kit.Gun ) ) extra = pointed;
		Shade( hud, AtLeft( 0, 300, 220, 20 ), Color.Black.WithAlpha( 0.3f ) );
		Picture( hud, "gradient_fadein", AtLeft( 0, 300, 220, 20 ), new Color( 0.9f, 0.95f, 1, 0.4f ) );
		Picture( hud, "ui_perforation", AtLeft( 0, 300, 80, 20 ), Color.White.WithAlpha( 0.6f ) );
		Write( hud, mount, Words( "MENU_PRIMARY_ATTRIBUTES", "Primary Attributes" ), 210 * unit, 310 * unit, KitSmall * unit, KitGrey, 1 );
		Shade( hud, AtLeft( 0, 320, 225, 106 ), Color.Black.WithAlpha( 0.3f ) );
		var table = mount.TableOf( "mp/attributestable.csv" ) ?? [];
		string[] rowOf( string id ) => table.FirstOrDefault( x => x.Length > 6 && x[1] == id );
		var (own, more) = (rowOf( gun ), extra == Kit.None ? null : rowOf( $"{gun}_{extra}" ));
		var names = new[] { Words( "MENU_ACCURACY1", "Accuracy:" ), Words( "MENU_DAMAGE", "Damage:" ), Words( "MENU_RANGE", "Range:" ), Words( "MENU_FIRE_RATE", "Fire Rate:" ), Words( "MENU_MOBILITY", "Mobility:" ) };
		for ( int i = 0; i < names.Length; i++ )
		{
			float y = 326 + 20 * i, whole = own?[i + 2].ToInt() ?? 0, change = more?[i + 2].ToInt() ?? 0, kept = Math.Clamp( whole + MathF.Min( 0, change ), 0, 100 );
			Write( hud, mount, names[i], 92 * unit, (y + 6) * unit, KitSmall * unit, KitGrey, 1 );
			Picture( hud, "-gradient", AtLeft( 98, y, 98, 12 ), Color.White.WithAlpha( 0.5f ) );
			void bar( Painter hud, float from, float to, Color color ) => Shade( hud, AtLeft( 98 + from * 0.98f, y, (to - from) * 0.98f, 12 ), color );
			bar( hud, 0, kept, new Color( 0.25f, 0.3f, 0.35f ) );
			Picture( hud, "gradient_fadein", AtLeft( 98, y, kept * 0.98f, 12 ), Color.White.WithAlpha( 0.3f ) );
			if ( change < 0 ) bar( hud, kept, whole, new Color( 0.4f, 0.15f, 0.15f ) );
			else if ( change > 0 ) bar( hud, whole, Math.Min( 100, whole + change ), new Color( 0.3f, 0.8f, 0.3f, 0.5f ) );
			for ( int mark = 1; mark < 4; mark++ ) Picture( hud, "line_vertical", AtLeft( 98 + 24.5f * mark, y + 12, 1, 3 ), Color.White );
		}
	}

	void DrawAttributes( Painter hud, GameMount mount, KitLayer? layer, string pointed ) => DrawAttributes( hud, mount, layer, pointed, EditedKit );

	/// <summary>Everything that's in a class, on the right.</summary>
	static void DrawCard( Painter hud, GameMount mount, Kit kit, string title )
	{
		float unit = Unit;
		var white = Color.White;
		var bar = new Color( 0.2f, 0.2f, 0.23f );
		Picture( hud, "gradient_center", AtRight( -354, 50, 278, 326 ), new Color( 0.3f, 0.3f, 0.33f, 0.6f ) );
		Picture( hud, "-gradient", AtRight( -374, 34, 20, 358 ), white.WithAlpha( 0.65f ) );
		Picture( hud, "gradient", AtRight( -76, 34, 20, 358 ), white.WithAlpha( 0.65f ) );
		if ( kit.Camo > 0 && Camo.Get( kit.Camo ) is { } camo ) for ( int i = 0; i < 4; i++ ) Picture( hud, camo.Icon, AtRight( -354 + i * 69.5f, 54, 69.5f, 80 ), white.WithAlpha( 0.5f ) );
		if ( kit.SideCamo > 0 && Camo.Get( kit.SideCamo ) is { } other ) for ( int i = 0; i < 4; i++ ) Picture( hud, other.Icon, AtRight( -354 + i * 69.5f, 142, 69.5f, 80 ), white.WithAlpha( 0.5f ) );
		static void strip( Painter hud, float y, float high, Color color )
		{
			Shade( hud, AtRight( -354, y, 278, high ), color );
			Picture( hud, "line_horizontal", AtRight( -354, y, 278, high ), new Color( 0.9f, 0.9f, 0.95f, 0.5f ) );
			Picture( hud, "gradient_top", AtRight( -354, y + high, 278, 16 ), Color.White.WithAlpha( 0.4f ) );
			if ( y > 34 ) Picture( hud, "gradient_bottom", AtRight( -354, y - 16, 278, 16 ), Color.White.WithAlpha( 0.4f ) );
		}
		strip( hud, 34, 20, bar );
		strip( hud, 134, 8, bar );
		strip( hud, 222, 16, bar );
		Shade( hud, AtRight( -354, 376, 278, 16 ), bar );
		Picture( hud, "line_horizontal", AtRight( -354, 376, 278, 16 ), new Color( 0.9f, 0.9f, 0.95f, 0.5f ) );
		Write( hud, mount, title, Screen.Width - 215 * unit, 44 * unit, KitLarge * unit, white, 0.5f );
		Write( hud, mount, Words( "MPUI_PERKS_AND_INVENTORY", "Perks & Inventory" ), Screen.Width - 215 * unit, 230 * unit, KitSmall * unit, white, 0.5f );

		static void gun( Painter hud, GameMount mount, string name, string extra, float y, bool main )
		{
			float unit = Unit;
			var icon = PictureOfGun( name );
			Picture( hud, icon, IsWide( icon ) ? AtRight( -276, y - 6, 180, 90 ) : AtRight( -190, y - 6, 90, 90 ), Color.White );
			Write( hud, mount, TitleOfGun( name ), Screen.Width - 350 * unit, (y + 14) * unit, KitLarge * unit, KitGold, 0 );
			if ( extra == Kit.None ) return;
			Picture( hud, PictureOfExtra( extra ), AtRight( -348, y + 26, 32, 32 ), Color.White );
			Write( hud, mount, TitleOfExtra( extra ), Screen.Width - 350 * unit, (y + 68) * unit, KitSmall * unit, KitGrey, 0 );
		}
		gun( hud, mount, kit.Gun, kit.Extra, 54, true );
		gun( hud, mount, kit.Side, kit.SideExtra, 142, false );

		for ( int i = 0; i < 3; i++ )
		{
			float y = 244 + 36 * i;
			var perk = Perks.Get( kit.Perks[i] );
			// What's on the gun can take the first place
			var takes = i > 0 ? null : Kit.TakesPerk( kit.Extra ) ? kit.Extra : Kit.TakesPerk( kit.SideExtra ) ? kit.SideExtra : null;
			var about = perk is not null ? CellWords( StatsOf( Perks.LockOf( perk.Id ) ), 7 ) : takes == "gl" ? Words( "PERKS_GRENADE_LAUNCHER_ATTACHMENT1", "" ) : takes is not null ? Words( "PERKS_GRIP_ATTACHMENT_", "" ) : "";
			Picture( hud, perk?.Icon ?? "specialty_null", AtRight( -350, y, 32, 32 ), white.WithAlpha( 0.65f ) );
			Write( hud, mount, perk?.Title ?? (takes is null ? Words( "PERKS_NONE", "None" ) : TitleOfExtra( takes )), Screen.Width - 314 * unit, (y + 9) * unit, KitSmall * unit, KitGold, 0 );
			if ( about.Length > 0 )
			{
				Picture( hud, "ui_arrow_right", AtRight( -318, y + 16, 14, 14 ), white.WithAlpha( 0.4f ) );
				Write( hud, mount, Fit( mount, about, 13 * unit, 220 * unit ), Screen.Width - 302 * unit, (y + 23) * unit, 13 * unit, KitGrey, 0 );
			}
			Shade( hud, AtRight( -354, y + 34, 278, 1 ), white.WithAlpha( 0.1f ) );
		}

		var stats = StatsOf( kit.Special );
		var kind = stats is null ? "" : stats[3];
		bool frags = kit.One == Perks.Frags, specials = kit.One == Perks.Specials;
		if ( frags || specials )
		{
			// Three of a kind have a row of their own above, so this is about the other ones
			Picture( hud, frags ? PictureOfGun( kit.Special ) : "weapon_fraggrenade", AtRight( -350, 347, 32, 32 ), white );
			Write( hud, mount, frags ? $"{TitleOfGun( kit.Special )} x 1" : Words( "PERKS_FRAG_X_1", "Frag x 1" ), Screen.Width - 314 * unit, 363 * unit, KitSmall * unit, KitGrey, 0 );
			return;
		}
		Picture( hud, "weapon_fraggrenade", AtRight( -356, 347, 32, 32 ), white );
		Picture( hud, PictureOfGun( kit.Special ), AtRight( -342, 347, 32, 32 ), white );
		Write( hud, mount, Words( $"PERKS_FRAG_1_{kind}", $"Frag / {TitleOfGun( kit.Special )} x 1" ), Screen.Width - 310 * unit, 363 * unit, KitSmall * unit, KitGrey, 0 );
	}
}

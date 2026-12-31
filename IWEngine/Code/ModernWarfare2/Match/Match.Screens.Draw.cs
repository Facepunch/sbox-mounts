using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// How the game's own screens look, by the measures of its menus
public sealed partial class Match
{
	/// <summary>The sizes of the letters that the menus use.</summary>
	const float TextSize = 18, SmallSize = 16, TitleSize = 24;
	/// <summary>How long the fog behind the menus takes to go around, and how wide its picture is.</summary>
	const float FogTime = 60, FogWide = 1708, BackWide = 854;

	static Color Dim => Color.White.WithAlpha( 0.65f );
	static Color Faint => Color.White.WithAlpha( 0.3f );
	static Color MenuGold => new( 1, 0.8f, 0.3f );
	static Color MenuRed => new( 0.85f, 0.4f, 0.4f );
	static Color MenuGreen => new( 0.55f, 0.93f, 0.56f );

	void DrawMenu( Painter hud, GameMount mount )
	{
		if ( !HasMenu ) return;
		if ( IsAt( Page.Strike ) )
		{
			DrawStrikeMap( hud, mount );
			return;
		}
		// The one that fills the screen, and all lists that are open over it
		int first = _layers.FindLastIndex( x => !IsPopup( x.Page ) );
		var whole = new Rect( 0, 0, Screen.Width, Screen.Height );
		if ( IsInLobby ) DrawFog( hud );
		else Shade( hud, whole, Color.Black.WithAlpha( 0.6f ) );
		Shade( hud, AtLeft( 0, 0, RowsWide, 480 ), IsInLobby ? Color.White.WithAlpha( 0.1f ) : Color.Black.WithAlpha( 0.25f ) );
		Picture( hud, "big_menu_lightfx", whole, Color.White.WithAlpha( IsInLobby ? 0.2f : 0.08f ) );
		DrawPage( hud, mount, _layers[first], first == _layers.Count - 1 );
		for ( int i = first + 1; i < _layers.Count; i++ ) DrawPopup( hud, mount, _layers[i], i == _layers.Count - 1 );
		Write( hud, mount, IsAt( Page.Lobby ) ? "LEAVE LOBBY" : Words( "MENU_BACK", "Back" ).ToUpperInvariant(), (RowsWide - 4) * Unit, BackPlace.Center.y, TextSize * Unit, BackPlace.IsInside( Mouse.Position ) ? Color.White : Dim, 1 );
	}

	/// <summary>A blurred soldier with clouds that drift both ways.</summary>
	static void DrawFog( Painter hud )
	{
		float high = Screen.Height, wide = MathF.Max( Screen.Width, BackWide * Unit ), fog = wide * FogWide / BackWide, at = RealTime.Now % FogTime / FogTime * wide;
		Shade( hud, new Rect( 0, 0, Screen.Width, high ), Color.Black );
		Picture( hud, "animbg_blur_back", new Rect( 0, 0, wide, high ), Color.White );
		Picture( hud, "animbg_blur_fogscroll", new Rect( -at, 0, fog, high ), Color.White.WithAlpha( 0.5f ) );
		Picture( hud, "animbg_blur_fogscroll", new Rect( at - wide, 0, fog, high ), Color.White.WithAlpha( 0.5f ) );
		Picture( hud, "animbg_blur_front", new Rect( 0, 0, wide, high ), Color.White );
	}

	string TitleOf( Page page ) => page switch
	{
		Page.Lobby => Words( "MENU_PRIVATE_MATCH_CAPS", "PRIVATE MATCH" ),
		Page.Maps => Words( "MENU_CHANGE_MAP_CAPS", "CHANGE MAP" ),
		Page.Options => Words( "MENU_GAME_SETUP_CAPS", "GAME SETUP" ),
		Page.People => "PLAYER MODEL",
		Page.Settings or Page.Pause => Words( "MENU_OPTIONS_CAPS", "OPTIONS" ),
		Page.Team => Words( "MPUI_CHANGE_TEAM", "Change Team" ).ToUpperInvariant(),
		Page.Choose => Words( "MPUI_CHOOSE_CLASS_CAP", "CHOOSE CLASS" ),
		Page.Classes or Page.Edit => Words( "MPUI_CREATE_A_CLASS_CAP", "CREATE A CLASS" ),
		Page.Streaks => Words( "MENU_KILLSTREAK_REWARDS_CAPS", "KILLSTREAK REWARDS" ),
		Page.Challenges or Page.Tasks => Words( "MPUI_CHALLENGE_CAP", "CHALLENGES" ),
		Page.Barracks => Words( "MPUI_BARRACKS_CAP", "BARRACKS" ),
		Page.Card => "CALLSIGN",
		Page.Titles => Words( "MENU_TITLE_CAPS", "TITLE" ),
		Page.Emblems => Words( "MENU_EMBLEM_CAPS", "EMBLEM" ),
		_ => ""
	};

	void DrawPage( Painter hud, GameMount mount, Layer layer, bool isTop )
	{
		float unit = Unit;
		// Long ones are written smaller
		float size = TitleSize * unit, room = (RowsWide - 8) * unit;
		if ( mount.BigFont is { } big && big.Measure( TitleOf( layer.Page ), size ) is var wide && wide > room ) size *= room / wide;
		WriteBig( hud, mount, TitleOf( layer.Page ), (RowsWide - 4) * unit, 14 * unit, size, Color.White, 1 );
		var rows = isTop ? Rows : RowsOf( layer );
		if ( layer.Page is Page.Titles or Page.Emblems ) DrawCells( hud, mount, layer, rows );
		else for ( int i = 0; i < rows.Length; i++ ) if ( PlaceOf( layer, i, rows.Length ) is { } place ) DrawRow( hud, mount, rows[i], place, i == layer.Choice, isTop );
		var row = rows.ElementAtOrDefault( layer.Choice );
		switch ( layer.Page )
		{
			case Page.Lobby: DrawLobbySide( hud, mount, row ); break;
			case Page.Maps: DrawMapSide( hud, mount, row ); break;
			case Page.Options or Page.Settings: DrawAbout( hud, mount, row, rows.Length ); break;
			case Page.People: DrawPersonSide( hud, mount ); break;
			case Page.Pause or Page.Team: DrawPauseSide( hud, mount ); break;
			case Page.Choose: DrawKitSide( hud, mount, layer.Choice, row ); break;
			case Page.Classes: DrawKitSide( hud, mount, GameClasses + layer.Choice, row ); break;
			case Page.Edit: DrawKitSide( hud, mount, GameClasses + layer.Number, row ); break;
			case Page.Streaks: DrawStreakSide( hud, mount, layer.Choice ); break;
			case Page.Challenges: DrawListSide( hud, mount, layer.Choice ); break;
			case Page.Tasks: DrawTaskSide( hud, mount, layer.Number, layer.Choice ); break;
			case Page.Barracks: DrawBarracksSide( hud, mount, row ); break;
			case Page.Card: DrawCardSide( hud, mount ); break;
		}
	}

	/// <summary>Words that end at the edge of the column, and the game's bar behind the one that's pointed at.</summary>
	static void DrawRow( Painter hud, GameMount mount, MenuRow row, Rect place, bool pointed, bool isTop )
	{
		float unit = Unit;
		if ( row.Line ) Shade( hud, new Rect( 0, place.Top - unit / 2, place.Width, unit ), Dim.WithAlpha( 0.4f ) );
		if ( pointed ) Picture( hud, "menu_button_selection_bar", new Rect( place.Right - 280 * unit, place.Top, 336 * unit, place.Height ), Color.White.WithAlpha( isTop ? 1 : 0.5f ) );
		var color = !row.Works ? Faint : pointed && isTop ? Color.White : Color.White.WithAlpha( 0.85f );
		Write( hud, mount, Fit( mount, row.Text, TextSize * unit, 204 * unit ), place.Right - 4 * unit, place.Center.y, TextSize * unit, color, 1 );
		var mark = new Rect( place.Right + (pointed ? 40 : 14) * unit, place.Top, 40 * unit, 20 * unit );
		if ( row.Locked ) Picture( hud, "specialty_locked", mark, Color.White );
		else if ( row.New ) Picture( hud, "specialty_new", mark, Color.White );
		else if ( row.Value is { } value ) Write( hud, mount, value, place.Right + 48 * unit, place.Center.y, TextSize * unit, pointed ? MenuGold : row.Works ? Dim : Faint, 0 );
	}

	/// <summary>A dark band over the whole width, with a list at the left and what it's about next to it.</summary>
	void DrawPopup( Painter hud, GameMount mount, Layer layer, bool isTop )
	{
		float unit = Unit;
		var panel = PanelOf( layer );
		var rows = isTop ? Rows : RowsOf( layer );
		if ( isTop ) Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.35f ) );
		if ( !isTop ) return;
		Shade( hud, new Rect( panel.Left - 2 * unit, panel.Top - 3 * unit, panel.Width + 4 * unit, panel.Height + 6 * unit ), Color.Black.WithAlpha( 0.5f ) );
		Shade( hud, panel, new Color( 0.13f, 0.13f, 0.13f ) );
		using ( hud.Scope() )
		{
			hud.Clip( panel, 0 );
			float fog = FogWide * unit, at = RealTime.Now % FogTime / FogTime * fog / 2;
			for ( int i = 0; i < 2; i++ ) Picture( hud, "mw2_popup_bg_fogscroll", new Rect( panel.Left - at + i * fog, panel.Top - 60 * unit, fog, 480 * unit ), Color.White.WithAlpha( 0.35f ) );
		}
		Shade( hud, new Rect( panel.Left, panel.Top, panel.Width, unit / 2 ), Dim );
		Shade( hud, new Rect( panel.Left, panel.Bottom - unit / 2, panel.Width, unit / 2 ), Dim );
		if ( layer.Page is Page.End or Page.Again or Page.Buy or Page.Rename )
		{
			DrawQuestion( hud, mount, layer, panel, rows );
			return;
		}
		Shade( hud, new Rect( 0, panel.Top, RowsWide * unit, 20 * unit ), Color.Black );
		WriteBig( hud, mount, TitleOfList( layer ), 6 * unit, panel.Top + 10 * unit, TextSize * unit, Color.White, 0 );
		Shade( hud, new Rect( RowsWide * unit, panel.Top, unit / 2, panel.Height ), Color.White.WithAlpha( 0.25f ) );
		for ( int i = 0; i < rows.Length; i++ )
		{
			if ( PlaceOf( layer, i, rows.Length ) is not { } place ) continue;
			var row = rows[i];
			if ( i == layer.Choice ) Picture( hud, "popup_button_selection_bar_flipped", new Rect( -56 * unit, place.Top, 272 * unit, place.Height ), Color.White );
			var color = !row.Works ? Faint : row.Has ? MenuGold : i == layer.Choice ? Color.White : Color.White.WithAlpha( 0.85f );
			Write( hud, mount, Fit( mount, row.Text, TextSize * unit, 154 * unit ), 6 * unit, place.Center.y, TextSize * unit, color, 0 );
			var mark = new Rect( 164 * unit, place.Top, 40 * unit, 20 * unit );
			if ( row.Locked ) Picture( hud, "specialty_locked", mark, Color.White );
			else if ( row.New ) Picture( hud, "specialty_new", mark, Color.White );
		}
		if ( rows.ElementAtOrDefault( layer.Choice ) is { } pointed ) DrawListSide( hud, mount, layer, panel, pointed );
	}

	/// <summary>Yes or no in the middle of the screen, or a name to type.</summary>
	void DrawQuestion( Painter hud, GameMount mount, Layer layer, Rect panel, MenuRow[] rows )
	{
		float unit = Unit, middle = panel.Center.x;
		var (title, text) = layer.Page switch
		{
			Page.Rename => (Words( "MENU_RENAME_CAPS", "RENAME" ), ""),
			Page.Buy => (Streak.All[layer.Number].Title, Career.Tokens > 0 ? "Use one of your unlocks for this killstreak?" : "You don't have an unlock left. Some levels come with one."),
			Page.Again => (Words( $"MENU_PRESTIGE_RESET_TITLE{layer.Number}", "Prestige" ), Words( $"MENU_PRESTIGE_RESET_WARNING{layer.Number}", "Start over with your rank and everything that came with it?" )),
			_ => Networking.IsHost ? (Words( "MPUI_END_GAME1", "End Game?" ), "This ends the match for everyone.") : (Words( "MPUI_LEAVE_GAME1", "Leave Game?" ), "")
		};
		WriteBig( hud, mount, title, middle, panel.Top + 16 * unit, TitleSize * unit, Color.White, 0.5f );
		Paragraph( hud, mount, text, panel.Left + 16 * unit, panel.Top + 40 * unit, panel.Width - 32 * unit, SmallSize * unit, Dim );
		if ( layer.Page == Page.Rename )
		{
			var line = AtMiddle( -120, 214, 240, 24 );
			Shade( hud, line, Color.Black.WithAlpha( 0.6f ) );
			Write( hud, mount, _newName + (RealTime.Now % 1 < 0.5f ? "_" : ""), line.Left + 8 * unit, line.Center.y, TextSize * unit, MenuGold, 0 );
		}
		for ( int i = 0; i < rows.Length; i++ )
		{
			if ( PlaceOf( layer, i, rows.Length ) is not { } place ) continue;
			if ( i == layer.Choice ) Shade( hud, place, Color.White.WithAlpha( 0.15f ) );
			Write( hud, mount, rows[i].Text, place.Center.x, place.Center.y, TextSize * unit, rows[i].Works ? i == layer.Choice ? Color.White : Dim : Faint, 0.5f );
		}
	}

	/// <summary>What the game has in its large letters.</summary>
	static void WriteBig( Painter hud, GameMount mount, string text, float x, float middle, float size, Color color, float align )
	{
		if ( mount.BigFont is not { } font )
		{
			Write( hud, mount, text, x, middle, size, color, align );
			return;
		}
		if ( string.IsNullOrEmpty( text ) ) return;
		x -= font.Measure( text, size ) * align;
		float shadow = MathF.Max( 1, size / 18 );
		font.Write( hud, text, x + shadow, middle - size / 2 + shadow, size, Color.Black.WithAlpha( color.a * 0.6f ) );
		font.Write( hud, text, x, middle - size / 2, size, color );
	}

	/// <summary>A picture that keeps its shape, as large as fits.</summary>
	static void PictureIn( Painter hud, string name, Rect room, Color tint )
	{
		if ( HudPicture.Load( name ) is not { IsValid: true } texture ) return;
		float scale = MathF.Min( room.Width / texture.Width, room.Height / texture.Height );
		var size = new Vector2( texture.Width, texture.Height ) * scale;
		hud.Texture( texture, new Rect( room.Center - size / 2, size ), tint );
	}

	/// <summary>What is pointed at in words, under the rows.</summary>
	void DrawAbout( Painter hud, GameMount mount, MenuRow row, int count )
	{
		if ( row?.About is not { Length: > 0 } about ) return;
		var place = AtRight( -272, RowsTop, 272, 20 );
		WriteBig( hud, mount, row.Text, place.Left, place.Center.y, TextSize * Unit, Color.White, 0 );
		Paragraph( hud, mount, about, place.Left, place.Bottom + 8 * Unit, 256 * Unit, SmallSize * Unit, Dim );
	}

	static void Paragraph( Painter hud, GameMount mount, string text, float x, float y, float wide, float size, Color color )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		foreach ( var part in text.Split( '\n' ) )
		{
			var line = "";
			foreach ( var word in part.Split( ' ' ) )
			{
				var longer = line == "" ? word : $"{line} {word}";
				if ( line != "" && Measure( mount, longer, size ) > wide )
				{
					Write( hud, mount, line, x, y, size, color, 0 );
					y += size * 1.05f;
					longer = word;
				}
				line = longer;
			}
			Write( hud, mount, line, x, y, size, color, 0 );
			y += size * 1.05f;
		}
	}
}

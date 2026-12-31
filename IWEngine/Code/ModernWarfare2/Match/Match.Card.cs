using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// The card that others see: a title with an emblem, the player's rank, and what comes with having them all
public sealed partial class Match
{
	/// <param name="Group">What the game puts it with, like perks or prestige.</param>
	sealed record CardTitle( string Id, string Text, string Picture, string Group );
	sealed record CardEmblem( string Id, string Icon );

	static string[][] _titlesOf, _emblemsOf;
	static CardTitle[] _titles = [];
	static CardEmblem[] _emblems = [];

	/// <summary>All that anyone can ever have, by the game's own table.</summary>
	static CardTitle[] Titles
	{
		get
		{
			if ( Mount?.TableOf( "mp/cardtitletable.csv" ) is not { } table || table == _titlesOf ) return _titles;
			_titlesOf = table;
			return _titles = table.Where( x => x.Length > 7 && x[0].StartsWith( "cardtitle_" ) && Ranks.CanOpen( x[0] ) ).Select( x => new CardTitle( x[0].Trim(), Words( x[1].Trim() ), x[2].Trim(), x[7].Trim() ) ).ToArray();
		}
	}

	static CardEmblem[] Emblems
	{
		get
		{
			if ( Mount?.TableOf( "mp/cardicontable.csv" ) is not { } table || table == _emblemsOf ) return _emblems;
			_emblemsOf = table;
			return _emblems = table.Where( x => x.Length > 1 && x[0].StartsWith( "cardicon_" ) && x[1].Trim() != "" && Ranks.CanOpen( x[0] ) ).Select( x => new CardEmblem( x[0].Trim(), x[1].Trim() ) ).ToArray();
		}
	}

	/// <summary>Everyone's title, emblem and how often they started over, with commas between.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> Cards { get; set; } = new();

	static string MyCard => $"{Career.Title},{Career.Emblem},{Career.Prestige}";
	string[] CardOf( Guid id ) => (id == MyId ? MyCard : Cards.GetValueOrDefault( id ))?.Split( ',' ) is { Length: 3 } card ? card : ["cardtitle_default", BotEmblem( id ), "0"];
	int PrestigeOf( Guid id ) => CardOf( id )[2].ToInt();
	/// <summary>Those who fight by themselves have one that comes with their name.</summary>
	string BotEmblem( Guid id ) => Bots.ContainsKey( id ) && Emblems is { Length: > 0 } all ? all[Math.Abs( id.GetHashCode() ) % Math.Min( all.Length, 60 )].Id : "cardicon_default";
	string RankIconOf( Guid id ) => Ranks.IconOf( Levels.GetValueOrDefault( id, 1 ), PrestigeOf( id ) );

	static MenuRow[] TitleRows => Titles.Select( x => Career.IsOpen( x.Id ) is var open ? new MenuRow( x.Text, () => Career.Title = x.Id, Id: x.Id, Works: open, Locked: !open, Has: x.Id == Career.Title ) : null ).ToArray();
	static MenuRow[] EmblemRows => Emblems.Select( x => Career.IsOpen( x.Id ) is var open ? new MenuRow( "", () => Career.Emblem = x.Id, Id: x.Id, Works: open, Locked: !open, Has: x.Id == Career.Emblem ) : null ).ToArray();

	MenuRow[] CardRows =>
	[
		new( Words( "MENU_TITLE_CAPS", "TITLE" ), () => Go( Page.Titles, 0, Math.Max( 0, Array.FindIndex( Titles, x => x.Id == Career.Title ) ) ), More: true ),
		new( Words( "MENU_EMBLEM_CAPS", "EMBLEM" ), () => Go( Page.Emblems, 0, Math.Max( 0, Array.FindIndex( Emblems, x => x.Id == Career.Emblem ) ) ), More: true ),
		StreaksRow with { Line = true }
	];

	MenuRow[] BarracksRows =>
	[
		ChallengesRow,
		new( Words( "MPUI_PRESTIGE_MODE_CAPS", "PRESTIGE MODE" ), () => Go( Page.Again, 1, 1 ), About: Career.Prestige >= Ranks.MostPrestige ? "You're as far as anyone can get." : Career.CanPrestige ? Words( "MENU_PRESTIGE_RESET_WARNING1", "Start over for a new sign of rank and one more class of your own." ) : $"Opens with all of the points for level {Ranks.Most}.", Works: Career.CanPrestige, Locked: !Career.CanPrestige )
	];

	/// <summary>The game asks three times before it takes everything away.</summary>
	void AgreeAgain()
	{
		if ( Top.Number < 3 )
		{
			int next = Top.Number + 1;
			Back();
			Go( Page.Again, next, 1 );
			return;
		}
		Career.StartOver();
		_nextTell = 0;
		if ( Career.Did( "ch_prestige" ) is { Length: > 0 } done )
		{
			var risen = new List<Rank>();
			foreach ( var step in done ) Complete( step, risen );
			Promote( risen );
		}
		Mount?.Sounds?.PlayFlat( "mp_level_up" );
		BackTo( Page.Barracks );
	}

	static void DrawTitle( Painter hud, GameMount mount, CardTitle title, Rect place )
	{
		if ( title is null ) return;
		Picture( hud, title.Picture, place, Color.White );
		float size = MathF.Min( place.Height * 0.5f, 18 * Unit );
		float wide = Measure( mount, title.Text, size ), most = place.Width - 10 * Unit;
		if ( wide > most ) size *= most / wide;
		Write( hud, mount, title.Text, place.Center.x, place.Center.y, size, Color.White, 0.5f );
	}

	/// <summary>Someone's card like the game shows it: the emblem at the left, the title next to it, and the name below.</summary>
	/// <param name="scale">1 is as large as in the game's own menus.</param>
	void DrawCard( Painter hud, GameMount mount, Guid id, string name, float x, float y, float scale = 1, float seen = 1, Color? color = null )
	{
		float unit = Unit * scale;
		var card = CardOf( id );
		Picture( hud, "playercard_bg", new Rect( x, y, 208 * unit, 48 * unit ), Color.Black.WithAlpha( 0.5f * seen ) );
		if ( Emblems.FirstOrDefault( e => e.Id == card[1] )?.Icon is { } emblem ) Picture( hud, emblem, new Rect( x, y, 48 * unit, 48 * unit ), Color.White.WithAlpha( seen ) );
		if ( Titles.FirstOrDefault( t => t.Id == card[0] ) is { } title && seen > 0.3f ) DrawTitle( hud, mount, title, new Rect( x + 48 * unit, y, 160 * unit, 32 * unit ) );
		PictureIn( hud, RankIconOf( id ), new Rect( x + 50 * unit, y + 32 * unit, 15 * unit, 15 * unit ), Color.White.WithAlpha( seen ) );
		Write( hud, mount, Fit( mount, name, 15 * unit, 136 * unit ), x + 68 * unit, y + 40 * unit, 15 * unit, (color ?? Color.White).WithAlpha( seen ), 0 );
	}

	/// <summary>Titles and emblems next to each other, and how to get the one that's pointed at.</summary>
	void DrawCells( Painter hud, GameMount mount, Layer layer, MenuRow[] rows )
	{
		float unit = Unit;
		DrawCard( hud, mount, MyId, Connection.Local?.DisplayName ?? "", 4 * unit, 40 * unit );
		Write( hud, mount, $"{rows.Count( x => x.Works )} / {rows.Length}", (RowsWide - 4) * unit, 102 * unit, SmallSize * unit, Dim, 1 );
		for ( int i = 0; i < rows.Length; i++ )
		{
			if ( PlaceOf( layer, i, rows.Length ) is not { } place ) continue;
			var row = rows[i];
			if ( row.Has ) Shade( hud, place.Grow( 2 * unit ), MenuGreen.WithAlpha( 0.8f ) );
			if ( i == layer.Choice ) Shade( hud, place.Grow( 2 * unit ), Color.White.WithAlpha( 0.8f ) );
			if ( layer.Page == Page.Titles )
			{
				if ( row.Works ) DrawTitle( hud, mount, Titles[i], place );
				else Picture( hud, "cardtitle_locked", place, Color.White );
				continue;
			}
			Shade( hud, place, new Color( 0.1f, 0.1f, 0.1f, 0.8f ) );
			PictureIn( hud, Emblems[i].Icon, place, Color.White.WithAlpha( row.Works ? 1 : 0.15f ) );
			if ( !row.Works ) PictureIn( hud, "specialty_locked", place, Color.White.WithAlpha( 0.7f ) );
		}
		if ( rows.ElementAtOrDefault( layer.Choice ) is not { } pointed ) return;
		WriteBig( hud, mount, pointed.Works ? pointed.Text : "LOCKED", 6 * unit, 132 * unit, TextSize * unit, Color.White, 0 );
		Paragraph( hud, mount, pointed.Works ? "" : Career.Missing( pointed.Id ), 6 * unit, 156 * unit, 200 * unit, SmallSize * unit, Dim );
	}

	void DrawCardSide( Painter hud, GameMount mount )
	{
		float unit = Unit, left = Screen.Width - 300 * unit;
		DrawCard( hud, mount, MyId, Connection.Local?.DisplayName ?? "", left, 40 * unit, 1.3f );
		DrawLevel( hud, mount, left, 120 * unit, 270 * unit );
		Write( hud, mount, Words( "MPUI_KILLSTREAKS", "Killstreaks" ), left, 178 * unit, TextSize * unit, Dim, 0 );
		for ( int i = 0; i < Streak.Slots; i++ )
		{
			var room = new Rect( left + i * 74 * unit, 190 * unit, 66 * unit, 64 * unit );
			Shade( hud, room, Color.Black.WithAlpha( 0.35f ) );
			if ( Streak.Get( Career.Streaks.ElementAtOrDefault( i ) ) is { } streak ) PictureIn( hud, streak.Icon, room, Color.White );
		}
	}

	void DrawBarracksSide( Painter hud, GameMount mount, MenuRow row )
	{
		float unit = Unit, left = Screen.Width - 300 * unit;
		DrawCard( hud, mount, MyId, Connection.Local?.DisplayName ?? "", left, 40 * unit, 1.3f );
		DrawLevel( hud, mount, left, 120 * unit, 270 * unit );
		Paragraph( hud, mount, row?.About, left, 184 * unit, 270 * unit, SmallSize * unit, Dim );
	}
}

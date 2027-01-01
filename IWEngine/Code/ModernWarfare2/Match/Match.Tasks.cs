using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// The game's own screens for challenges: its lists at first, and then what's on one of them
public sealed partial class Match
{
	static bool HasChallenges => Career.IsOpen( Ranks.ChallengeFeature );

	/// <summary>Everything on a list, with all steps of each together.</summary>
	static Challenge[][] TasksOf( int list ) => Ranks.Lists.ElementAtOrDefault( list ) is { } tasks ? Ranks.Challenges.Where( x => x.List == tasks.Id && (!x.Key.StartsWith( "pr_" ) || Career.Prestige > 0) ).GroupBy( x => x.Key ).Select( x => x.ToArray() ).ToArray() : [];
	static bool IsDone( Challenge[] steps ) => Career.IsDone( steps[^1] );
	/// <summary>The one to do next, or the last one.</summary>
	static Challenge StepOf( Challenge[] steps ) => steps.FirstOrDefault( x => !Career.IsDone( x ) ) ?? steps[^1];
	static int ListOf( string gun ) => Array.FindIndex( Ranks.Lists, x => x.Gun == gun );
	static string CountOf( Challenge step ) => $"{Math.Min( Career.Done( step ), step.Need ) / step.Scale} / {step.Need / step.Scale}";

	MenuRow[] ChallengeRows
	{
		get
		{
			MenuRow group( bool second, int number, string title ) => GunsOf( second, number ).Where( x => ListOf( x ) >= 0 ).ToArray() is { Length: > 0 } guns ? new( title.ToUpperInvariant(), () =>
			{
				if ( guns.Length == 1 ) Go( Page.Tasks, ListOf( guns[0] ) );
				else Go( Page.TaskGuns, (second ? SecondSide : 0) + number, 0, RowsTop + Top.Choice * RowStep );
			}, Line: second && number == 0, More: true ) : null;
			return
			[
				.. GroupsOf( false ).Select( ( x, i ) => group( false, i, x.Title ) ).Concat( GroupsOf( true ).Select( ( x, i ) => group( true, i, x.Title ) ) ).Where( x => x is not null ),
				.. Ranks.Lists.Select( ( x, i ) => (List: x, i) ).Where( x => x.List.Gun is null ).Select( ( x, at ) => new MenuRow( x.List.Title.ToUpperInvariant(), () => Go( Page.Tasks, x.i ), Id: x.List.Id, Line: at == 0, More: true, Works: TasksOf( x.i ).Length > 0 ) )
			];
		}
	}

	MenuRow[] TaskGunRows( int number ) => GunsOf( number >= SecondSide, number % SecondSide ).Where( x => ListOf( x ) >= 0 ).Select( x => new MenuRow( TitleOfGun( x ), () =>
	{
		Back();
		Go( Page.Tasks, ListOf( x ) );
	}, Id: x, Works: Career.IsOpen( x ), Locked: !Career.IsOpen( x ) ) ).ToArray();

	static MenuRow[] TaskRows( int list ) => TasksOf( list ).Select( x => StepOf( x ) is var step && Career.IsOpen( x[0] ) is var open ? new MenuRow( step.Title, null, IsDone( x ) ? Words( "MPUI_DONE_CAPS", "DONE" ) : null, Id: x[0].Key, Works: open && x[0].Works, Locked: !open ) : null ).ToArray();

	/// <summary>What a list is about, and how much of it is done.</summary>
	void DrawListSide( Painter hud, GameMount mount, int choice )
	{
		float unit = Unit;
		var all = Enumerable.Range( 0, Ranks.Lists.Length ).SelectMany( TasksOf ).ToArray();
		DrawLevel( hud, mount, Screen.Width - 272 * unit, 28 * unit, 260 * unit );
		var place = AtRight( -272, 78, 260, 20 );
		void bar( Painter hud, string text, int has, int most )
		{
			Shade( hud, place, Color.Black.WithAlpha( 0.35f ) );
			Shade( hud, new Rect( place.Left, place.Top, place.Width * has / Math.Max( 1, most ), place.Height ), Color.White.WithAlpha( 0.15f ) );
			Write( hud, mount, text, place.Left + 4 * unit, place.Center.y, SmallSize * unit, Dim, 0 );
			Write( hud, mount, $"{has} / {most}", place.Right - 4 * unit, place.Center.y, SmallSize * unit, Color.White, 1 );
			place = new Rect( place.Left, place.Top + 22 * unit, place.Width, place.Height );
		}
		if ( Rows.ElementAtOrDefault( choice )?.Id is { } id && Array.FindIndex( Ranks.Lists, x => x.Id == id ) is >= 0 and var list && TasksOf( list ) is var some ) bar( hud, Ranks.Lists[list].Title, some.Count( IsDone ), some.Length );
		bar( hud, Words( "MPUI_CHALLENGES", "Challenges" ), all.Count( IsDone ), all.Length );
		bar( hud, Words( "MENU_PLAYERCARD_TITLES", "Titles" ), Titles.Count( x => Career.IsOpen( x.Id ) ), Titles.Length );
		bar( hud, Words( "MENU_PLAYERCARD_ICONS", "Emblems" ), Emblems.Count( x => Career.IsOpen( x.Id ) ), Emblems.Length );
	}

	/// <summary>All about one challenge, in the middle, with bars next to the list.</summary>
	void DrawTaskSide( Painter hud, GameMount mount, int list, int choice )
	{
		float unit = Unit;
		var tasks = TasksOf( list );
		var layer = Top;
		for ( int i = 0; i < tasks.Length; i++ )
		{
			if ( PlaceOf( layer, i, tasks.Length ) is not { } place || !Career.IsOpen( tasks[i][0] ) || IsDone( tasks[i] ) ) continue;
			var step = StepOf( tasks[i] );
			var room = new Rect( place.Right + (i == choice ? 48 : 14) * unit, place.Center.y - 3 * unit, 40 * unit, 6 * unit );
			Shade( hud, room, Color.Black.WithAlpha( 0.55f ) );
			Shade( hud, new Rect( room.Left, room.Top, room.Width * Math.Clamp( Career.Done( step ) / (float)step.Need, 0, 1 ), room.Height ), new Color( 1, 1, 0.25f, 0.65f ) );
		}
		if ( tasks.ElementAtOrDefault( choice ) is not { } steps ) return;
		var (shown, open) = (StepOf( steps ), Career.IsOpen( steps[0] ));
		float left = Screen.Width - 332 * unit, wide = 316 * unit, y = 38 * unit;
		var panel = new Rect( left - 10 * unit, 28 * unit, wide + 16 * unit, 190 * unit );
		Shade( hud, panel, Color.Black.WithAlpha( 0.45f ) );
		WriteBig( hud, mount, shown.Title, left, y + 4 * unit, TextSize * unit, Color.White, 0 );
		Write( hud, mount, IsDone( steps ) ? Words( "MPUI_DONE_CAPS", "DONE" ) : open ? CountOf( shown ) : "", left + wide, y + 4 * unit, TextSize * unit, MenuGold, 1 );
		Paragraph( hud, mount, shown.About, left, y + 28 * unit, wide, SmallSize * unit, Dim );
		var room2 = new Rect( left, y + 72 * unit, wide, 8 * unit );
		Shade( hud, room2, Color.White.WithAlpha( 0.12f ) );
		if ( open ) Shade( hud, new Rect( room2.Left, room2.Top, room2.Width * Math.Clamp( Career.Done( shown ) / (float)shown.Need, 0, 1 ), room2.Height ), new Color( 1, 1, 0.25f, 0.65f ) );
		Write( hud, mount, $"{shown.Points} XP", left, y + 94 * unit, SmallSize * unit, Color.White, 0 );
		var below = !steps[0].Works ? "This can't be done yet: matches have nothing for it so far." : !open ? $"Opens at level {Math.Max( Ranks.LevelFor( steps[0].Key ), Ranks.Lists[list].Gun is { } gun ? Ranks.LevelFor( gun ) : 1 )}." : "";
		Paragraph( hud, mount, below, left, y + 112 * unit, wide, SmallSize * unit, MenuGold );
		if ( below == "" ) DrawPrizes( hud, mount, shown, left, y + 106 * unit, wide );
	}

	/// <summary>What comes with a step of a challenge.</summary>
	static void DrawPrizes( Painter hud, GameMount mount, Challenge step, float x, float y, float wide )
	{
		float unit = Unit;
		foreach ( var prize in Ranks.Unlocks.Where( x => x.Task == step.Name && Ranks.CanOpen( x.Name ) ).Take( 4 ) )
		{
			var room = new Rect( x, y, 36 * unit, 36 * unit );
			switch ( prize.Type )
			{
				case "title" when Titles.FirstOrDefault( t => t.Id == prize.Name ) is { } title:
					DrawTitle( hud, mount, title, new Rect( x, y, 140 * unit, 28 * unit ) );
					x += 146 * unit;
					break;
				case "icon" when Emblems.FirstOrDefault( t => t.Id == prize.Name ) is { } emblem:
					PictureIn( hud, emblem.Icon, room, Color.White );
					x += 42 * unit;
					break;
				case "attachment" or "camo" when prize.Name.Split( ' ' ) is { Length: 2 } parts:
					PictureIn( hud, PictureOfExtra( parts[1] ) ?? Camo.All.FirstOrDefault( c => c.Id == parts[1] )?.Icon, room, Color.White );
					Write( hud, mount, TitleOfExtra( parts[1] ), x + 40 * unit, room.Center.y, SmallSize * unit, Color.White, 0 );
					x += 136 * unit;
					break;
				case "perk" when Perks.Get( prize.Name ) is { } perk:
					PictureIn( hud, perk.Icon, room, Color.White );
					x += 42 * unit;
					break;
			}
			if ( x > Screen.Width - 80 * unit ) return;
		}
	}
}

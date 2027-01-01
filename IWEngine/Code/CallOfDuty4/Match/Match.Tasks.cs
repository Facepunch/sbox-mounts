using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// The game's own screens for challenges: its lists at first, and then what's on one of them
public sealed partial class Match
{
	const float TaskRowHigh = 14, TaskRowStep = 16, BoxLeft = 46, BoxTop = 70, BoxWide = 540, BoxHigh = 338, HalfLeft = 322, HalfWide = 260;

	/// <summary>Which list is open, from 1.</summary>
	int _tier = 1;

	static Color TaskGrey => new( 0.7f, 0.75f, 0.75f );
	static Color TaskDone => new( 0.55f, 0.95f, 0.55f );
	static bool HasChallenges => Career.IsOpen( Ranks.ChallengeFeature );

	/// <summary>Everything on a list, with all steps of each together.</summary>
	static Challenge[][] TasksOf( int tier ) => Ranks.Challenges.Where( x => x.Tier == tier ).GroupBy( x => x.Key ).Select( x => x.ToArray() ).ToArray();
	static bool IsDone( Challenge[] steps ) => Career.Done( steps[^1] ) >= steps[^1].Need;
	/// <summary>The one to do next, or the last one.</summary>
	static Challenge StepOf( Challenge[] steps ) => steps.FirstOrDefault( x => Career.Done( x ) < x.Need ) ?? steps[^1];
	static bool IsOpenTier( int tier ) => TasksOf( tier ).Any( x => Career.IsOpen( x[0] ) );

	/// <summary>A place on a screen that's as wide as the game's, in the middle of this one.</summary>
	static Rect InMiddle( float x, float y, float wide, float high ) => new( Screen.Width / 2 + (x - 320) * Unit, y * Unit, wide * Unit, high * Unit );

	KitButton[] TaskButtons
	{
		get
		{
			var back = new KitButton( AtLeft( 8, 454, 60, 20 ), Words( "MENU_BACK", "Back" ), LeaveKit );
			if ( _kitPage == KitPage.Tiers )
				return [.. Ranks.Tiers.Select( ( x, i ) => IsOpenTier( x.Number ) is var open ? new KitButton( AtLeft( 0, 34 + i * KitButtonStep, 220, KitButtonHigh ), x.Title, () => OpenTier( x.Number ), null, open, !open ) : null ), back];
			return [.. TasksOf( _tier ).Select( ( x, i ) => new KitButton( InMiddle( BoxLeft + 16, BoxTop + 12 + i * TaskRowStep, HalfWide - 28, TaskRowHigh ), StepOf( x ).Title, () => { }, x[0].Key, true, !Career.IsOpen( x[0] ) ) ), back];
		}
	}

	void OpenTier( int tier )
	{
		_tier = tier;
		OpenKit( KitPage.Tier );
	}

	void DrawTasks( Painter hud, GameMount mount, int choice )
	{
		float unit = Unit;
		var buttons = TaskButtons;
		if ( _kitPage == KitPage.Tiers )
		{
			for ( int i = 0; i < buttons.Length; i++ ) DrawKitButton( hud, mount, buttons[i], i == choice, false, i == buttons.Length - 1 );
			for ( int i = 0; i < Ranks.Tiers.Length; i++ )
			{
				var all = TasksOf( Ranks.Tiers[i].Number );
				if ( buttons[i].Works ) Write( hud, mount, $"{all.Count( IsDone )}/{all.Length}", buttons[i].Place.Right + 8 * unit, buttons[i].Place.Center.y, 14 * unit, KitGrey, 0 );
			}
			if ( Ranks.Tiers.ElementAtOrDefault( choice ) is { } pointed )
			{
				Picture( hud, "ui_arrow_right", AtLeft( 3, 310, 10, 10 ), Color.White.WithAlpha( 0.3f ) );
				Write( hud, mount, IsOpenTier( pointed.Number ) ? pointed.About : pointed.Locked, 15 * unit, 315 * unit, KitSmall * unit, KitGrey, 0 );
			}
			DrawTotals( hud, mount );
			return;
		}

		Frame( hud, InMiddle( BoxLeft, BoxTop, BoxWide, BoxHigh ), new Color( 0.17f, 0.17f, 0.19f ) );
		Picture( hud, "line_horizontal", InMiddle( BoxLeft, BoxTop, BoxWide, BoxHigh ), new Color( 0.8f, 0.8f, 0.8f, 0.45f ) );
		Shade( hud, InMiddle( BoxLeft + 8, BoxTop + 8, HalfWide, BoxHigh - 12 ), Color.Black.WithAlpha( 0.7f ) );
		Shade( hud, InMiddle( HalfLeft, BoxTop + 38, HalfWide, BoxHigh - 42 ), Color.Black.WithAlpha( 0.5f ) );
		Picture( hud, "ui_perforation", InMiddle( BoxLeft + BoxWide - 64, BoxTop + 4, 64, 16 ), Color.White );
		Picture( hud, "ui_perforation", InMiddle( BoxLeft + BoxWide - 64, BoxTop + 20, 64, 16 ), Color.White );
		var tier = Ranks.Tiers.FirstOrDefault( x => x.Number == _tier );
		Write( hud, mount, tier?.About, InMiddle( HalfLeft + HalfWide / 2, 0, 0, 0 ).Left, (BoxTop + 23) * unit, KitLarge * unit, TaskGrey, 0.5f );

		var tasks = TasksOf( _tier );
		for ( int i = 0; i < tasks.Length; i++ )
		{
			var (button, steps) = (buttons[i], tasks[i]);
			var place = button.Place;
			bool points = i == choice, done = IsDone( steps ), works = steps[0].Works;
			if ( points )
			{
				var light = new Color( 0.8f, 0.85f, 0.95f, 0.25f );
				Picture( hud, "gradient_fadein", new Rect( place.Left, place.Top, place.Width - 3.5f * unit, place.Height ), light );
				Picture( hud, "button_highlight_end", new Rect( place.Right - 3.5f * unit, place.Top, 3.5f * unit, place.Height ), light );
			}
			var color = !works || button.Locked ? KitFaint : done ? TaskDone : points ? Color.White : TaskGrey;
			var step = StepOf( steps );
			Write( hud, mount, button.Text, place.Left + 4 * unit, place.Center.y, 15 * unit, color, 0 );
			if ( button.Locked ) Picture( hud, "specialty_locked", new Rect( place.Right - 34 * unit, place.Top - unit, 32 * unit, 16 * unit ), Color.White );
			else if ( works ) Write( hud, mount, done ? "Done" : CountOf( step ), place.Right - 6 * unit, place.Center.y, 13 * unit, color, 1 );
		}
		DrawKitButton( hud, mount, buttons[^1], choice == buttons.Length - 1, false, true );
		if ( tasks.ElementAtOrDefault( choice ) is { } shown ) DrawTask( hud, mount, shown );
	}

	static string CountOf( Challenge step ) => $"{Math.Min( Career.Done( step ), step.Need ) / step.Scale}/{step.Need / step.Scale}";

	/// <summary>All about one challenge, at the right.</summary>
	static void DrawTask( Painter hud, GameMount mount, Challenge[] steps )
	{
		float unit = Unit, left = InMiddle( HalfLeft, 0, 0, 0 ).Left, top = (BoxTop + 38) * unit;
		var step = StepOf( steps );
		bool open = Career.IsOpen( steps[0] ), done = IsDone( steps );
		void line( Painter hud, float y )
		{
			Shade( hud, new Rect( left + 2 * unit, top + (y - 2) * unit, (HalfWide - 4) * unit, 2 * unit ), Color.Black.WithAlpha( 0.35f ) );
			Shade( hud, new Rect( left + 2 * unit, top + y * unit, (HalfWide - 4) * unit, 2 * unit ), new Color( 0.75f, 0.8f, 0.9f, 0.2f ) );
		}
		if ( open ) Picture( hud, "gradient_fadein", new Rect( left + 2 * unit, top + 2 * unit, (HalfWide - 4) * unit * Math.Clamp( Career.Done( step ) / (float)step.Need, 0, 1 ), 22 * unit ), new Color( 0.8f, 0.8f, 0.83f, 0.3f ) );
		Write( hud, mount, step.Title, left + 6 * unit, top + 13 * unit, KitSmall * unit, KitGold, 0 );
		if ( !open ) Picture( hud, "specialty_locked", new Rect( left + (HalfWide - 44) * unit, top + 4 * unit, 40 * unit, 18 * unit ), new Color( 0.8f, 0.9f, 1, 0.65f ) );
		else Write( hud, mount, done ? "Done" : CountOf( step ), left + (HalfWide - 8) * unit, top + 13 * unit, KitSmall * unit, done ? TaskDone : TaskGrey, 1 );
		Paragraph( hud, mount, step.About, left + 6 * unit, top + 37 * unit, (HalfWide - 14) * unit, KitSmall * unit, TaskGrey );
		line( hud, 104 );
		Write( hud, mount, Words( "MENU_XP_REWARD", "XP Reward:" ), left + 6 * unit, top + 117 * unit, KitSmall * unit, TaskGrey, 0 );
		Write( hud, mount, step.Points.ToString(), left + 90 * unit, top + 117 * unit, KitSmall * unit, TaskGrey, 0 );
		line( hud, 132 );
		var below = !steps[0].Works ? "This can't be done yet: matches have nothing for it so far." : !open ? $"Opens at level {Ranks.LevelFor( steps[0] )}." : step.OpensTitle;
		Paragraph( hud, mount, below, left + 6 * unit, top + 145 * unit, (HalfWide - 14) * unit, KitSmall * unit, open && steps[0].Works ? TaskGrey : KitGold );
		if ( steps[0].Gun is { } gun ) DrawPrizes( hud, mount, gun, steps, new Vector2( left + 8 * unit, top + 186 * unit ) );
	}

	/// <summary>Everything that a gun can get by this challenge, and gold for all of them.</summary>
	static void DrawPrizes( Painter hud, GameMount mount, string gun, Challenge[] steps, Vector2 at )
	{
		float unit = Unit, size = 46 * unit, gap = 15 * unit;
		var prizes = steps.Select( x => (Id: x.Opens?.Split( ' ' ) is { Length: 2 } parts ? parts[1] : null, Need: (int?)x.Need) ).Where( x => x.Id is not null ).ToList();
		if ( steps[0].Heads && Camo.For( gun ).Any( x => x.Id == Camo.Golden ) ) prizes.Add( (Camo.Golden, null) );
		for ( int i = 0; i < prizes.Count; i++ )
		{
			var (id, need) = prizes[i];
			bool has = Career.IsOpen( gun, id );
			var place = new Rect( at.x + i * (size + gap), at.y, size, size );
			Shade( hud, place.Grow( unit ), has ? TaskDone.WithAlpha( 0.5f ) : Color.White.WithAlpha( 0.12f ) );
			Shade( hud, place, Color.Black.WithAlpha( 0.6f ) );
			Picture( hud, id.StartsWith( "camo_" ) ? Camo.All.FirstOrDefault( x => x.Id == id )?.Icon : PictureOfExtra( id ), place, Color.White.WithAlpha( has ? 1 : 0.35f ) );
			if ( !has ) Picture( hud, "specialty_locked", new Rect( place.Left + 7 * unit, place.Center.y - 8 * unit, 32 * unit, 16 * unit ), Color.White );
			Write( hud, mount, Fit( mount, TitleOfExtra( id ), 11 * unit, size + gap - 2 * unit ), place.Center.x, place.Bottom + 9 * unit, 11 * unit, has ? Color.White : KitGrey, 0.5f );
			Write( hud, mount, need is { } count ? count.ToString() : "All", place.Center.x, place.Bottom + 21 * unit, 11 * unit, KitGrey, 0.5f );
		}
	}

	/// <summary>How far the player has come, at the right.</summary>
	void DrawTotals( Painter hud, GameMount mount )
	{
		float unit = Unit, left = Screen.Width - 354 * unit, wide = 278 * unit, y = 60 * unit;
		DrawLevel( hud, mount, left, y, wide );
		var all = Ranks.Tiers.SelectMany( x => TasksOf( x.Number ) ).ToArray();
		var camos = GunGroups.SelectMany( x => x.Guns ).SelectMany( x => Camo.For( x ).Where( y => y.Number > 0 ).Select( y => Career.IsOpen( x, y.Id ) ) ).ToArray();
		y += 52 * unit;
		foreach ( var (text, has, most) in new[] { ("Challenges completed", all.Count( IsDone ), all.Length), ("Camouflage patterns", camos.Count( x => x ), camos.Length), ("Golden guns", GunGroups.SelectMany( x => x.Guns ).Count( x => Camo.For( x ).Any( y => y.Id == Camo.Golden ) && Career.IsOpen( x, Camo.Golden ) ), GunGroups.SelectMany( x => x.Guns ).Count( x => Camo.For( x ).Any( y => y.Id == Camo.Golden ) )) } )
		{
			Shade( hud, new Rect( left, y, wide, 24 * unit ), Color.Black.WithAlpha( 0.5f ) );
			Picture( hud, "gradient_fadein", new Rect( left, y, wide * has / Math.Max( 1, most ), 24 * unit ), new Color( 0.8f, 0.8f, 0.83f, 0.3f ) );
			Write( hud, mount, text, left + 8 * unit, y + 12 * unit, 15 * unit, KitGrey, 0 );
			Write( hud, mount, $"{has} / {most}", left + wide - 8 * unit, y + 12 * unit, 15 * unit, Color.White, 1 );
			y += 28 * unit;
		}
	}
}

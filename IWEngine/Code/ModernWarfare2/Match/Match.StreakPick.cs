using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// The screen where players pick their three rewards
public sealed partial class Match
{
	MenuRow[] StreakRows => Streak.All.Select( ( x, i ) =>
	{
		bool has = Career.HasStreak( x.Id ), picked = Career.Streaks.Contains( x.Id );
		return new MenuRow( $"{x.Title}  ({x.Kills})", () => PickStreak( i ), Id: x.Id, About: x.About, Locked: !has, Has: picked, Value: picked ? "ON" : null );
	} ).ToArray();

	void PickStreak( int number )
	{
		var reward = Streak.All[number];
		if ( !Career.HasStreak( reward.Id ) )
		{
			Go( Page.Buy, number );
			return;
		}
		// The one that needs as many kills makes room
		if ( !Career.Streaks.Contains( reward.Id ) && Career.Streaks.FirstOrDefault( x => Streak.Get( x )?.Kills == reward.Kills ) is { } same ) Career.Toggle( same );
		if ( !Career.Toggle( reward.Id ) ) Mount?.Sounds?.PlayFlat( "mp_ui_decline" );
		_rows = null;
	}

	void DrawStreakSide( Painter hud, GameMount mount, int choice )
	{
		if ( Streak.All.ElementAtOrDefault( choice ) is not { } reward ) return;
		float unit = Unit;
		var place = AtRight( -272, RowsTop, 256, 128 );
		Shade( hud, place, Color.Black.WithAlpha( 0.45f ) );
		PictureIn( hud, reward.Icon, place.Shrink( 8 * unit ), Career.HasStreak( reward.Id ) ? Color.White : Color.White.WithAlpha( 0.35f ) );
		WriteBig( hud, mount, reward.Title, place.Left, place.Bottom + 16 * unit, TitleSize * unit, Color.White, 0 );
		Write( hud, mount, $"{reward.Kills} kills", place.Left, place.Bottom + 36 * unit, TextSize * unit, MenuGold, 0 );
		Paragraph( hud, mount, reward.About, place.Left, place.Bottom + 54 * unit, 250 * unit, SmallSize * unit, Dim );
		if ( !Career.HasStreak( reward.Id ) ) Write( hud, mount, Career.Tokens > 0 ? "Click to unlock it" : "Unlocks come with higher levels", place.Left, place.Bottom + 108 * unit, SmallSize * unit, MenuRed, 0 );
		// The three that are picked, and how many more could be opened
		float y = 330;
		Write( hud, mount, $"{Career.Streaks.Length} / {Streak.Slots} selected     Unlocks: {Math.Max( 0, Career.Tokens )}", place.Left, y * unit, SmallSize * unit, Color.White, 0 );
		for ( int i = 0; i < Streak.Slots; i++ )
		{
			var slot = AtRight( -272 + i * 72, y + 12, 64, 64 );
			Shade( hud, slot, Color.Black.WithAlpha( 0.45f ) );
			if ( Streak.Get( Career.Streaks.ElementAtOrDefault( i ) ) is not { } own ) continue;
			PictureIn( hud, own.Icon, slot.Shrink( 6 * unit ), Color.White );
			Write( hud, mount, own.Kills.ToString(), slot.Right - 4 * unit, slot.Bottom - 8 * unit, SmallSize * unit, MenuGold, 1 );
		}
	}
}

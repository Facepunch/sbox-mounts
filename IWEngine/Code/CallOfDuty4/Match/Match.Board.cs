using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// The scores of everyone, for as long as the key is held and when it's over
public sealed partial class Match
{
	const string BoardKey = "Score";
	const float BoardWide = 500, RowHigh = 18, BannerHigh = 35;
	const float ScoreAt = 270, KillsAt = 326, AssistsAt = 376, DeathsAt = 428, PingAt = 476;
	bool _showsBoard;

	/// <summary>How the match stands, along the upper edge of the screen.</summary>
	void DrawStanding( Painter hud, GameMount mount )
	{
		if ( IsExtra )
		{
			DrawExtraStanding( hud, mount );
			return;
		}
		float unit = Unit;
		var (own, best, nation, others) = Standing;
		var color = nation == "british" ? Color.Black : SoldierKind.ColorOf( nation );
		void line( Painter hud, float y, float high, Color color ) => Picture( hud, "line_horizontal_scorebar", new Rect( 0, y * unit, Screen.Width, high * unit ), color );
		line( hud, 4, 2, Color.White );
		line( hud, 6, 1, Color.Black.WithAlpha( 0.5f ) );
		line( hud, 7, 18, color );
		line( hud, 25, 1, Color.Black.WithAlpha( 0.5f ) );
		line( hud, 26, 2, Color.White );
		Picture( hud, SoldierKind.FlagOf( nation ), AtLeft( 0, 0, 36, 36 ), Color.White );
		Stand( hud, mount, own.ToString(), 36 * unit, 24 * unit, 19 * unit, Color.White );
		Picture( hud, SoldierKind.FlagOf( others ), AtLeft( 95, 0, 36, 36 ), Color.White );
		Stand( hud, mount, best.ToString(), 134 * unit, 24 * unit, 19 * unit, Color.White );
		string state = own > best ? "Winning" : own < best ? "Losing" : "Tied";
		if ( Phase != MatchPhase.Over ) Stand( hud, mount, $"{state} with {own} of {Limit}", Screen.Width / 2, 23 * unit, 18 * unit, Color.White, 0.5f );
		if ( HasEnd && Phase != MatchPhase.Over ) Stand( hud, mount, Clock( Ends ), Screen.Width - 6 * unit, 24 * unit, 19 * unit, TimeColor, 1 );
	}

	void DrawBoard( Painter hud, GameMount mount, float top )
	{
		float unit = Unit, wide = BoardWide * unit, left = Screen.Width / 2 - wide / 2, y = top * unit;
		var all = Everyone().OrderByDescending( x => x.Score ).ThenBy( x => x.Deaths ).ThenBy( x => x.Name ).ToArray();
		var title = $"{GameTitle}{(Map is { } map && MapKind.Find( map.Map ) is { } kind ? $" - {kind.Title}" : "")}";
		if ( !IsTeams ) y = DrawRows( hud, mount, all, null, left, y );
		// The player's own side comes first
		else foreach ( var team in IsExtra ? [Team.Allies] : TeamOf( MyId ) == Team.Axis ? new[] { Team.Axis, Team.Allies } : [Team.Allies, Team.Axis] )
			y = DrawRows( hud, mount, all.Where( x => x.Team == team ).ToArray(), team, left, y ) + 6 * unit;
		Write( hud, mount, title, left, y + 9 * unit, 14 * unit, Color.White.WithAlpha( 0.75f ), 0 );
	}

	/// <summary>One list of people.</summary>
	/// <returns>Where it ends.</returns>
	float DrawRows( Painter hud, GameMount mount, Fighter[] fighters, Team? team, float left, float y )
	{
		float unit = Unit, wide = BoardWide * unit, high = RowHigh * unit, head = BannerHigh * unit;
		var nation = NationOf( team ?? TeamOf( MyId ) );
		var color = team is null ? new Color( 0.42f, 0.42f, 0.44f ) : SoldierKind.ColorOf( nation );
		Shade( hud, new Rect( left, y, wide, head ), Color.Black.WithAlpha( 0.72f ) );
		Picture( hud, "gradient_fadein", new Rect( left, y, wide, head ), color.WithAlpha( 0.3f ) );
		Shade( hud, new Rect( left, y, wide, head ), color.WithAlpha( 0.3f ) );
		float foot = y + head - 5 * unit;
		if ( team is { } side )
		{
			Picture( hud, SoldierKind.FlagOf( nation ), new Rect( left + 3 * unit, y + unit, 33 * unit, 33 * unit ), Color.White );
			var name = $"{SoldierKind.NationTitle( nation )} ( {fighters.Length} )";
			float size = MathF.Min( 21, 21 * 190 * unit / MathF.Max( 1, Measure( mount, name, 21 * unit ) ) ) * unit;
			Write( hud, mount, name, left + 42 * unit, y + head / 2, size, Color.White, 0 );
			Write( hud, mount, (side == Team.Allies ? AlliesScore : AxisScore).ToString(), left + ScoreAt * unit, y + 11 * unit, 21 * unit, Color.White, 0.5f );
		}
		foreach ( var (text, x) in new[] { ("Score", ScoreAt), ("Kills", KillsAt), ("Assists", AssistsAt), ("Deaths", DeathsAt), ("Ping", PingAt) } ) Stand( hud, mount, text, left + x * unit, foot, 13 * unit, Color.White.WithAlpha( 0.8f ), 0.5f );
		y += head + unit;
		for ( int i = 0; i < fighters.Length; i++ )
		{
			var one = fighters[i];
			bool mine = one.Id == MyId;
			Shade( hud, new Rect( left, y, wide, high - unit ), Color.Black.WithAlpha( 0.72f ) );
			Shade( hud, new Rect( left, y, wide, high - unit ), color.WithAlpha( mine ? 0.3f : i % 2 == 0 ? 0.16f : 0.09f ) );
			// Everyone's own line is the one in gold
			var text = mine ? KitGold : new Color( 0.8f, 0.8f, 0.8f );
			float middle = y + (high - unit) / 2;
			Write( hud, mount, Levels.GetValueOrDefault( one.Id, 1 ).ToString(), left + 12 * unit, middle, 12 * unit, text, 0.5f );
			Picture( hud, RankIcon( Levels.GetValueOrDefault( one.Id ) ), new Rect( left + 22 * unit, y + unit / 2, 16 * unit, 16 * unit ), Color.White );
			Write( hud, mount, Fit( mount, one.Name, 15 * unit, 190 * unit ), left + 42 * unit, middle, 15 * unit, text, 0 );
			foreach ( var (number, x) in new[] { (one.Score, ScoreAt), (one.Kills, KillsAt), (one.Assists, AssistsAt), (one.Deaths, DeathsAt) } ) Write( hud, mount, number.ToString(), left + x * unit, middle, 15 * unit, text, 0.5f );
			Write( hud, mount, one.IsBot ? "BOT" : ((int)(Connection.Find( one.Id )?.Ping ?? 0)).ToString(), left + PingAt * unit, middle, 13 * unit, one.IsBot ? Grey : text, 0.5f );
			y += high;
		}
		return y;
	}
}

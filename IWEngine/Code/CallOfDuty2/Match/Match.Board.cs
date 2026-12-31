using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty2;

// The scores of everyone, for as long as the key is held and when it's over
public sealed partial class Match
{
	const string BoardKey = "Score";
	const float BoardWide = 440, RowHigh = 16;
	bool _showsBoard;

	void DrawBoard( Painter hud, GameMount mount, float top )
	{
		float unit = Unit, wide = BoardWide * unit, left = Screen.Width / 2 - wide / 2, y = top * unit;
		var all = Everyone().OrderByDescending( x => x.Score ).ThenBy( x => x.Deaths ).ThenBy( x => x.Name ).ToArray();
		var title = $"{ModeTitle( IsTeams )}{(Map is { } map && MapKind.Find( map.Map ) is { } kind ? $" - {kind.Title}" : "")}";
		Write( hud, mount, title, left, y - 12 * unit, 18 * unit, Color.White, 0 );
		Write( hud, mount, $"Score limit {Limit}", left + wide, y - 12 * unit, 13 * unit, Grey, 1 );
		if ( !IsTeams )
		{
			DrawRows( hud, mount, all, null, left, y );
			return;
		}
		// The side that leads comes first
		foreach ( var team in AxisScore > AlliesScore ? new[] { Team.Axis, Team.Allies } : [Team.Allies, Team.Axis] )
		{
			y = DrawRows( hud, mount, all.Where( x => x.Team == team ).ToArray(), team, left, y ) + 10 * unit;
		}
	}

	/// <summary>One list of people.</summary>
	/// <returns>Where it ends.</returns>
	float DrawRows( Painter hud, GameMount mount, Fighter[] fighters, Team? team, float left, float y )
	{
		float unit = Unit, wide = BoardWide * unit, high = RowHigh * unit;
		float head = (team is null ? 18 : 30) * unit;
		var color = team switch { Team.Allies => new Color( 0.12f, 0.25f, 0.12f ), Team.Axis => new Color( 0.3f, 0.12f, 0.1f ), _ => new Color( 0.18f, 0.17f, 0.13f ) };
		Shade( hud, new Rect( left, y, wide, head ), color.WithAlpha( 0.85f ) );
		float x = left + 8 * unit;
		if ( team is { } side )
		{
			Picture( hud, $"hudicon_{NationOf( side )}", new Rect( x, y + 4 * unit, 22 * unit, 22 * unit ), Color.White );
			Write( hud, mount, $"{SoldierKind.NationTitle( NationOf( side ) )} ({fighters.Length})", x + 30 * unit, y + head / 2, 18 * unit, Color.White, 0 );
			Write( hud, mount, (side == Team.Allies ? AlliesScore : AxisScore).ToString(), left + 300 * unit, y + head / 2, 20 * unit, Color.White, 0.5f );
		}
		else Write( hud, mount, "Score", left + 300 * unit, y + head / 2, 12 * unit, Grey, 0.5f );
		Write( hud, mount, "Deaths", left + 360 * unit, y + head / 2, 12 * unit, Grey, 0.5f );
		Write( hud, mount, "Ping", left + 414 * unit, y + head / 2, 12 * unit, Grey, 0.5f );
		y += head;
		for ( int i = 0; i < fighters.Length; i++ )
		{
			var one = fighters[i];
			bool mine = one.Id == MyId;
			Shade( hud, new Rect( left, y, wide, high ), mine ? new Color( 0.45f, 0.4f, 0.12f, 0.75f ) : Color.Black.WithAlpha( i % 2 == 0 ? 0.6f : 0.48f ) );
			var text = Color.White;
			Write( hud, mount, Fit( mount, one.Name, 13 * unit, 240 * unit ), left + 12 * unit, y + high / 2, 13 * unit, text, 0 );
			Write( hud, mount, one.Score.ToString(), left + 300 * unit, y + high / 2, 13 * unit, text, 0.5f );
			Write( hud, mount, one.Deaths.ToString(), left + 360 * unit, y + high / 2, 13 * unit, text, 0.5f );
			Write( hud, mount, one.IsBot ? "BOT" : ((int)(Connection.Find( one.Id )?.Ping ?? 0)).ToString(), left + 414 * unit, y + high / 2, 13 * unit, one.IsBot ? Grey : text, 0.5f );
			y += high;
		}
		return y;
	}
}

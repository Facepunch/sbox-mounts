namespace IWEngine.WorldAtWar;

// The scores of everyone, for as long as the key is held and when the game is over
public sealed partial class ZombiesMode
{
	const string BoardKey = "Score";
	const float BoardTop = 190, BoardOverTop = 350, RowHeight = 40, RowGap = 5, NameWidth = 270, ColumnWidth = 108;
	const int Smears = 4;
	/// <summary>Players have these colors in turn.</summary>
	static Color[] PlayerColors => [Color.White, new( 0.486f, 0.812f, 0.933f ), new( 0.965f, 0.792f, 0.314f ), new( 0.514f, 0.925f, 0.533f )];
	static Color Pale => new( 0.85f, 0.83f, 0.78f );

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Kills { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Downs { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Revives { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Headshots { get; set; } = new();
	[Sync( SyncFlags.FromHost )] TimeSince SinceBegin { get; set; }

	(string Title, NetDictionary<Guid, int> Counts)[] Columns => [(Words( "CGAME_SB_SCORE", "Score" ), Points), (Words( "CGAME_SB_KILLS", "Kills" ), Kills), (Words( "CGAME_SB_DOWNS", "Downs" ), Downs), (Words( "CGAME_SB_REVIVES", "Revives" ), Revives), (Words( "CGAME_SB_HEADSHOTS", "Headshots" ), Headshots)];
	bool _showsBoard;
	float _lasted;

	static void Count( NetDictionary<Guid, int> counts, PlayerController player ) => counts[IdOf( player )] = counts.GetValueOrDefault( IdOf( player ) ) + 1;

	void ForgetCounts()
	{
		foreach ( var counts in new[] { Kills, Downs, Revives, Headshots } ) counts.Clear();
		SinceBegin = 0;
	}

	static string Clock( float seconds ) => TimeSpan.FromSeconds( Math.Max( 0, seconds ) ) is var time && time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{(int)time.TotalMinutes}:{time:ss}";

	string HordeName => Map is { } map && MapKind.Find( map.Map ) is { } kind ? kind.Title : "Survival";

	/// <summary>Like in the original, everyone's row is a smear of blood.</summary>
	void DrawBoard( Painter hud, GameMount mount, float top, float unit )
	{
		var everyone = Connection.All.OrderByDescending( x => Points.GetValueOrDefault( x.Id ) ).ThenBy( x => x.DisplayName ).ToArray();
		var joined = Connection.All.OrderBy( x => x.ConnectionTime ).ToArray();
		var alive = Alive( Scene ).Where( x => !IsOut( x ) ).Select( IdOf ).ToHashSet();
		var columns = Columns;
		float width = (NameWidth + columns.Length * ColumnWidth) * unit, x = Screen.Width / 2 - width / 2, y = top * unit, height = RowHeight * unit;
		float Column( int i ) => x + (NameWidth + (i + 0.5f) * ColumnWidth) * unit;

		Write( hud, mount, HordeName, x + 16 * unit, y, 36 * unit, Color.White, 0 );
		Write( hud, mount, $"Round {Round}   {Clock( _lasted )}", x + width - 16 * unit, y, 28 * unit, Pale, 1 );
		y += 40 * unit;
		for ( int i = 0; i < columns.Length; i++ ) Write( hud, mount, columns[i].Title, Column( i ), y, 23 * unit, Pale, 0.5f );
		y += 18 * unit;

		for ( int row = 0; row < everyone.Length; row++ )
		{
			var player = everyone[row];
			float middle = y + height / 2, start = x + 20 * unit;
			bool mine = player == Connection.Local, lives = alive.Contains( player.Id );
			// The picture has empty space around the blood
			Picture( hud, mount, $"scorebar_zom_long_{row % Smears + 1}", new Rect( x - 6 * unit, y - 5 * unit, width + 12 * unit, height + 10 * unit ), mine ? OwnSmear : Smear );
			if ( !lives )
			{
				Picture( hud, mount, "hud_status_dead", new Rect( start, middle - 12 * unit, 24 * unit, 24 * unit ), Color.White );
				start += 32 * unit;
			}
			var color = Bleeding.ContainsKey( player.Id ) && lives ? KeyColor : PlayerColors[Array.IndexOf( joined, player ) % PlayerColors.Length];
			Write( hud, mount, Fit( mount, player.DisplayName, 28 * unit, x + (NameWidth - 8) * unit - start ), start, middle, 28 * unit, color.WithAlpha( lives ? 1 : 0.6f ), 0 );
			for ( int i = 0; i < columns.Length; i++ ) Write( hud, mount, columns[i].Counts.GetValueOrDefault( player.Id ).ToString(), Column( i ), middle, 28 * unit, Color.White, 0.5f );
			y += height + RowGap * unit;
		}
	}

	/// <summary>The own row stands out a little.</summary>
	static Color OwnSmear => new( 0.5f, 0.02f, 0.01f );

	/// <summary>Cut off what is too long.</summary>
	static string Fit( GameMount mount, string text, float size, float width )
	{
		if ( Measure( mount, text, size ) <= width ) return text;
		while ( text.Length > 1 && Measure( mount, text + "...", size ) > width ) text = text[..^1];
		return text + "...";
	}

	static void Shade( Painter hud, Rect rect, Color color ) => hud.Texture( Texture.White, rect, color );
}

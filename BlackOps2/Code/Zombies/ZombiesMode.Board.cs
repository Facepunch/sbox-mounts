namespace BlackOps2;

// The scores of everyone, for as long as the key is held and when the game is over
public sealed partial class ZombiesMode
{
	const string BoardKey = "Score";
	const float BoardTop = 190, BoardOverTop = 350, IconSize = 88, IconGap = 14, RowHeight = 34, RowGap = 3, NameWidth = 250, ColumnWidth = 92, PingWidth = 48;
	/// <summary>Slower connections than these lose another bar.</summary>
	static int[] PingSteps => [100, 200, 300];
	/// <summary>Players have these colors in turn.</summary>
	static Color[] PlayerColors => [Color.White, new( 0.486f, 0.812f, 0.933f ), new( 0.965f, 0.792f, 0.314f ), new( 0.514f, 0.925f, 0.533f )];
	static Color Pale => new( 0.85f, 0.83f, 0.78f );

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Kills { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Downs { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Revives { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Headshots { get; set; } = new();
	[Sync( SyncFlags.FromHost )] TimeSince SinceBegin { get; set; }

	(string Title, NetDictionary<Guid, int> Counts)[] Columns => [("Score", Points), ("Kills", Kills), ("Downs", Downs), ("Revives", Revives), ("Headshots", Headshots)];
	bool _showsBoard;
	float _lasted;

	static void Count( NetDictionary<Guid, int> counts, PlayerController player ) => counts[IdOf( player )] = counts.GetValueOrDefault( IdOf( player ) ) + 1;

	void ForgetCounts()
	{
		foreach ( var counts in new[] { Kills, Downs, Revives, Headshots } ) counts.Clear();
		SinceBegin = 0;
	}

	static string Clock( float seconds ) => TimeSpan.FromSeconds( Math.Max( 0, seconds ) ) is var time && time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{(int)time.TotalMinutes}:{time:ss}";

	static string HordeName => Current?.Map is { } map && MapKind.Find( map.Map ) is { } kind ? kind.Title : Horde switch { Horde.TranZit => "TranZit", Horde.Nuketown => "Nuketown Zombies", Horde.Hazmat => "Nuketown Hazmat", _ => "Survival" };

	void DrawBoard( Painter hud, GameMount mount, float top, float unit )
	{
		var everyone = Connection.All.OrderByDescending( x => Points.GetValueOrDefault( x.Id ) ).ThenBy( x => x.DisplayName ).ToArray();
		var alive = Alive( Scene ).Where( x => !IsOut( x ) ).Select( IdOf ).ToHashSet();
		var columns = Columns;
		float table = NameWidth + columns.Length * ColumnWidth + PingWidth, width = IconSize + IconGap + table;
		float left = Screen.Width / 2 - width / 2 * unit, x = left + (IconSize + IconGap) * unit, right = x + table * unit, y = top * unit;
		float Column( int i ) => x + (NameWidth + i * ColumnWidth) * unit;

		float high = MathF.Max( 58 + everyone.Length * (RowHeight + RowGap), IconSize );
		Shade( hud, new Rect( left - 18 * unit, y - 14 * unit, (width + 36) * unit, (high + 28) * unit ), Color.Black.WithAlpha( 0.55f ) );
		Picture( hud, mount, Horde == Horde.TranZit ? "faction_tranzit" : "faction_cdc", new Rect( left, y + (high - IconSize) / 2 * unit, IconSize * unit, IconSize * unit ), Color.White );
		Write( hud, mount, $"{HordeName} - Round {Round}", x, y + 12 * unit, 26 * unit, Color.White, 0 );
		Write( hud, mount, Clock( _lasted ), right, y + 12 * unit, 26 * unit, Color.White, 1 );
		y += 32 * unit;
		for ( int i = 0; i < columns.Length; i++ ) Write( hud, mount, columns[i].Title, Column( i ) + ColumnWidth / 2 * unit, y + 10 * unit, 19 * unit, Pale, 0.5f );
		y += 24 * unit;

		foreach ( var player in everyone )
		{
			float height = RowHeight * unit, middle = y + height / 2;
			bool mine = player == Connection.Local, lives = alive.Contains( player.Id );
			var color = PlayerColors[Array.IndexOf( Connection.All.OrderBy( c => c.ConnectionTime ).ToArray(), player ) % PlayerColors.Length];
			Shade( hud, new Rect( x, y, table * unit, height ), (mine ? new Color( 0.32f, 0.3f, 0.27f ) : new Color( 0.16f, 0.15f, 0.14f )).WithAlpha( 0.75f ) );
			for ( int i = 0; i < columns.Length; i += 2 ) Shade( hud, new Rect( Column( i ), y, ColumnWidth * unit, height ), Color.Black.WithAlpha( 0.3f ) );
			float start = x + 10 * unit;
			if ( !lives )
			{
				Picture( hud, mount, "hud_status_dead", new Rect( start, y + 5 * unit, 24 * unit, 24 * unit ), Color.White );
				start += 30 * unit;
			}
			else if ( Bleeding.ContainsKey( player.Id ) )
			{
				Picture( hud, mount, ReviveIcon, new Rect( start, y + 5 * unit, 24 * unit, 24 * unit ), KeyColor );
				start += 30 * unit;
			}
			Write( hud, mount, Fit( mount, player.DisplayName, 25 * unit, x + (NameWidth - 8) * unit - start ), start, middle, 25 * unit, color.WithAlpha( lives ? 1 : 0.6f ), 0 );
			for ( int i = 0; i < columns.Length; i++ ) Write( hud, mount, columns[i].Counts.GetValueOrDefault( player.Id ).ToString(), Column( i ) + ColumnWidth / 2 * unit, middle, 25 * unit, color, 0.5f );
			Picture( hud, mount, $"ping_bar_0{4 - PingSteps.Count( step => player.Ping > step )}", new Rect( right - (PingWidth + 22) / 2 * unit, middle - 11 * unit, 22 * unit, 22 * unit ), Color.White );
			y += height + RowGap * unit;
		}
	}

	/// <summary>Cut off what is too long.</summary>
	static string Fit( GameMount mount, string text, float size, float width )
	{
		if ( Measure( mount, text, size ) <= width ) return text;
		while ( text.Length > 1 && Measure( mount, text + "...", size ) > width ) text = text[..^1];
		return text + "...";
	}

	static void Shade( Painter hud, Rect rect, Color color ) => hud.Texture( Texture.White, rect, color );
}

using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// The menu behind the escape key, and what everyone can set for themselves
public sealed partial class Match
{
	static MenuRow StreaksRowOf( Action pick ) => new( Words( "MENU_KILLSTREAK_REWARDS_CAPS", "KILLSTREAK REWARDS" ), pick, Works: Career.IsOpen( Ranks.StreakFeature ), Locked: !Career.IsOpen( Ranks.StreakFeature ), New: IsNew( Ranks.StreakFeature ), About: Career.IsOpen( Ranks.StreakFeature ) ? null : Career.Missing( Ranks.StreakFeature ), More: true );
	MenuRow StreaksRow => StreaksRowOf( () => Go( Page.Streaks ) );
	MenuRow CardRow => new( "CALLSIGN", () => Go( Page.Card ), More: true );
	MenuRow ChallengesRow => new( Words( "MPUI_CHALLENGE_CAP", "CHALLENGES" ), () => Go( Page.Challenges ), Works: HasChallenges, Locked: !HasChallenges, New: IsNew( Ranks.ChallengeFeature ), About: HasChallenges ? null : Career.Missing( Ranks.ChallengeFeature ), More: true );
	MenuRow BarracksRow => new( Words( "MPUI_BARRACKS_CAP", "BARRACKS" ), () => Go( Page.Barracks ), More: true );

	MenuRow[] PauseRows =>
	[
		new( Words( "MPUI_CHOOSE_CLASS_CAP", "CHOOSE CLASS" ), () => Go( Page.Choose, 0, OpenClass ), More: true ),
		.. IsTeams ? new MenuRow[] { new( Words( "MPUI_CHANGE_TEAM", "Change Team" ).ToUpperInvariant(), () => Go( Page.Team, 0, MyTeam ), More: true ) } : [],
		CreateRow, StreaksRow with { Line = false }, CardRow, ChallengesRow,
		new( Words( "MENU_OPTIONS_CAPS", "OPTIONS" ), () => Go( Page.Settings ), Line: true, More: true ),
		new( "S&BOX MENU", () => Game.Overlay.ShowPauseMenu() ),
		.. Networking.IsHost ? new MenuRow[] { new( "LOBBY", EnterLobby ) } : [],
		new( (Networking.IsHost ? Words( "MENU_END_GAME", "End Game" ) : Words( "MENU_LEAVE_GAME", "Leave Game" )).ToUpperInvariant(), () => Go( Page.End, 0, 1 ), Line: true )
	];

	MenuRow[] TeamRows => Enumerable.Range( 0, 3 ).Select( x => new MenuRow( x == 0 ? TeamTitles[0] : SoldierKind.NationTitle( NationOf( (Team)x ) ), () =>
	{
		(MyTeam, _nextTell) = (x, 0);
		CloseMenu();
	}, Has: x == MyTeam, Value: x == MyTeam ? "*" : null ) ).ToArray();

	static MenuRow[] SettingRows =>
	[
		new( "Grenades", () => HoldsGrenades = !HoldsGrenades, HoldsGrenades ? "Keys and Hands" : "Keys Only", "With keys, G and T throw them right away, and holding on cooks them. With hands, you can also switch to them like to a gun." ),
		new( "Hit Markers", () => HitMarkers = !HitMarkers, YesOrNo( HitMarkers ), "A cross and a sound when you hit someone." ),
		new( "Smoke and Dust", () => PictureReader.HazeStrength = After( [25, 50, 75, 100], PictureReader.HazeStrength ), $"{PictureReader.HazeStrength}%", "How thick it looks to you. Smoke grenades always hide as much." ),
		new( "Gun Menu Key", () => OpensGuns = (GunMenuKey)(((int)OpensGuns + 1) % Enum.GetValues<GunMenuKey>().Length), OpensGuns.ToString(), "Opens attachments and camouflage for the Modern Warfare 2 gun in your hands, while no match is going on." ),
		new( "s&box Settings", () => Game.Overlay.ShowSettingsModal(), About: "Sound, mouse and graphics.", Line: true )
	];

	void EndMatch()
	{
		CloseMenu();
		if ( !Networking.IsHost )
		{
			Game.Close();
			return;
		}
		if ( Phase == MatchPhase.Over ) Enabled = false;
		_ends = true;
		Finish();
	}

	/// <summary>What is played and where, with the map from above.</summary>
	void DrawPauseSide( Painter hud, GameMount mount )
	{
		float unit = Unit;
		var nation = NationOf( MyId );
		PictureIn( hud, SoldierKind.FlagOf( nation ), AtLeft( 44, 292, 128, 128 ), Color.White.WithAlpha( 0.28f ) );
		WriteBig( hud, mount, TitleOfMode( Played ), Screen.Width - 268 * unit, 14 * unit, TitleSize * unit, Color.White, 0 );
		Paragraph( hud, mount, AboutMode( Played ), Screen.Width - 268 * unit, 38 * unit, 256 * unit, SmallSize * unit, Dim );
		if ( Map is null || MapKind.Find( Map.Map ) is not { } kind || StrikeMap is not { } map ) return;
		float shrinks = 240 * unit / MathF.Max( map.Frame.Width, map.Frame.Height );
		var room = AtRight( -260, 135, 240, 240 );
		var size = map.Frame.Size * shrinks;
		Shade( hud, room.Grow( unit / 2 ), Color.White.WithAlpha( 0.35f ) );
		Shade( hud, room, new Color( 0.1f, 0.11f, 0.11f, 0.95f ) );
		DrawWholeMap( hud, (new Rect( room.Center - size / 2, size ), map.NorthWest, map.SouthEast) );
		Picture( hud, "minimap_scanlines", room, new Color( 0.64f, 0.74f, 0.71f, 0.5f ) );
		Shade( hud, AtRight( -260, 115, 240, 20 ), Color.Black.WithAlpha( 0.35f ) );
		WriteBig( hud, mount, kind.Title, Screen.Width - 256 * unit, 125 * unit, TextSize * unit, Color.White, 0 );
	}
}

using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// Points for a player's career, and big news about it in the middle of the screen
public sealed partial class Match
{
	/// <summary>Every player's level, which they tell by themselves.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Levels { get; set; } = new();

	sealed record Notice( string Title, string Text, string More, string Icon, string Sound, string Voice );
	const float NoticeTime = 4;
	readonly Queue<Notice> _notices = [];
	Notice _notice;
	RealTimeSince _sinceNotice = 100;
	/// <summary>How long this player was a part of the match, and what they got for it in the end.</summary>
	float _played;
	int _bonus;

	/// <summary>Give someone points, on the host.</summary>
	/// <param name="gun">What they killed with, or an empty text.</param>
	void Reward( Guid who, int points, string gun = "", bool head = false )
	{
		if ( points > 0 && !Bots.ContainsKey( who ) ) Earn( who, points, gun ?? "", head );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Earn( Guid who, int points, string gun, bool head )
	{
		if ( who == MyId && !Application.IsDedicatedServer ) Current?.Gain( points, gun, head );
	}

	void Gain( int points, string gun, bool head )
	{
		var risen = Career.Earn( points ).ToList();
		if ( gun != "" )
			foreach ( var done in Career.Count( gun.Split( '_' )[0], head ) )
			{
				Complete( done, risen );
			}
		Promote( risen );
	}

	/// <summary>A challenge is done, or one step of it.</summary>
	/// <param name="risen">Gets the ranks that its points are enough for.</param>
	void Complete( Challenge done, List<Rank> risen )
	{
		var opens = done.Opens?.Split( ' ' ) is { Length: 2 } parts ? $"{TitleOfGun( parts[0] )}: {TitleOfExtra( parts[1] )}" : "";
		_notices.Enqueue( new( Words( "MP_CHALLENGE_COMPLETED", "Challenge Completed!" ), $"{done.Title}  +{done.Points}", opens, null, "mp_challenge_complete", null ) );
		risen.AddRange( Career.Earn( done.Points ) );
	}

	void Promote( List<Rank> risen )
	{
		if ( risen.Count == 0 ) return;
		var rank = risen[^1];
		_notices.Enqueue( new( Words( "RANK_PROMOTED", "You've been promoted!" ), $"{rank.Title}  ({rank.Number})", string.Join( ", ", risen.SelectMany( x => x.Opens ).Select( TitleOfLock ).Where( x => x is not null ).Distinct() ) is { Length: > 0 } opened ? $"Unlocked: {opened}" : "", rank.Icon, "mp_level_up", "promoted" ) );
		Career.Save( true );
	}

	/// <summary>What the ranks open, in words.</summary>
	static string TitleOfLock( string what ) => what switch
	{
		"feature_demolitions" => ClassTitle( 3 ),
		"feature_sniper" => ClassTitle( 4 ),
		Ranks.ClassFeature => Words( "MPUI_CREATE_A_CLASS", "Create a Class" ),
		Ranks.ChallengeFeature => "Challenges",
		_ when what.StartsWith( "tier_" ) => what[5..].Split( '_' )[0].ToInt() is > Ranks.GunTiers and var tier ? $"{Ranks.Tiers.FirstOrDefault( x => x.Number == tier )?.Title} Challenges" : null,
		_ when what.StartsWith( "ch_" ) => null,
		_ when what.Split( ' ' ) is { Length: 2 } parts => $"{TitleOfGun( parts[0] )} {TitleOfExtra( parts[1] )}",
		_ when what.StartsWith( "specialty_" ) || what == GunKind.Claymore => TitleOfPerk( what == GunKind.Claymore ? Perks.Claymore : what ),
		_ => Mount?.GetGun( $"{what}_mp" )?.Title
	};

	/// <summary>Points for having been there until the end, more for those who won and those of a higher rank.</summary>
	void GainBonus( bool? wins )
	{
		float share = wins switch { true => 1, false => 0.5f, _ => 0.75f };
		_bonus = (int)(share * _played / 60 * (3 + Career.Level * 0.5f));
		_played = 0;
		if ( _bonus > 0 ) Gain( _bonus, "", false );
		Career.Save( true );
	}

	void TendCareer()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( Phase == MatchPhase.Play && TeamOf( MyId ) != Team.None ) _played += Time.Delta;
		else if ( Phase == MatchPhase.Off ) _played = 0;
		TendRun();
		Career.Save();
		if ( Phase == MatchPhase.Off ) _notices.Clear();
		if ( _sinceNotice < NoticeTime || !_notices.TryDequeue( out var next ) ) return;
		(_notice, _sinceNotice) = (next, 0);
		if ( next.Sound is { } sound ) Mount?.Sounds?.PlayFlat( sound );
		if ( next.Voice is { } voice ) Speak( NationOf( MyId ), voice );
	}

	void DrawNotice( Painter hud, GameMount mount )
	{
		if ( _sinceNotice > NoticeTime || _notice is not { } notice ) return;
		float unit = Unit, middle = Screen.Width / 2, seen = MathF.Min( 1, MathF.Min( _sinceNotice * 4, NoticeTime - _sinceNotice ) ), y = 96 * unit;
		// It comes out big and settles down
		float size = MathX.Lerp( 34, 24, MathF.Min( 1, _sinceNotice * 5 ) ) * unit;
		Write( hud, mount, notice.Title, middle, y, size, Gold.WithAlpha( seen ), 0.5f );
		Write( hud, mount, notice.Text, middle, y + 21 * unit, 16 * unit, Color.White.WithAlpha( seen ), 0.5f );
		Write( hud, mount, notice.More, middle, y + 37 * unit, 13 * unit, Grey.WithAlpha( seen ), 0.5f );
		if ( notice.Icon is { } icon ) Picture( hud, icon, new Rect( middle - 21 * unit, y + (notice.More is { Length: > 0 } ? 48 : 34) * unit, 42 * unit, 42 * unit ), Color.White.WithAlpha( seen ) );
	}

	/// <summary>How far it is to the next rank, along the lower edge of the screen.</summary>
	void DrawProgress( Painter hud )
	{
		if ( Career.Rank is not { } rank ) return;
		const int Ticks = 10;
		float share = rank.Next > 0 ? Math.Clamp( (Career.Points - rank.From) / (float)rank.Next, 0, 1 ) : 1, unit = Unit, foot = Screen.Height, tick = Screen.Width / Ticks;
		Shade( hud, new Rect( 0, foot - 8 * unit, Screen.Width, 8 * unit ), Color.Black.WithAlpha( 0.25f ) );
		Picture( hud, "scorebar_fadein", new Rect( 0, foot - 6 * unit, Screen.Width * share, 4 * unit ), KitGold.WithAlpha( 0.75f ) );
		for ( int i = 0; i < Ticks; i++ ) Picture( hud, "hud_xpticker480ws", new Rect( i * tick, foot - 7 * unit, tick, 6 * unit ), Color.White.WithAlpha( 0.75f ) );
	}

	/// <summary>The player's rank with how far it is to the next one.</summary>
	void DrawLevel( Painter hud, GameMount mount, float left, float top, float wide )
	{
		if ( Career.Rank is not { } rank ) return;
		float unit = Unit, share = rank.Next > 0 ? Math.Clamp( (float)(Career.Points - rank.From) / rank.Next, 0, 1 ) : 1;
		Shade( hud, new Rect( left, top, wide, 34 * unit ), Color.Black.WithAlpha( 0.62f ) );
		Picture( hud, rank.Icon, new Rect( left + 4 * unit, top + 3 * unit, 28 * unit, 28 * unit ), Color.White );
		Write( hud, mount, $"{rank.Number}  {rank.Title}", left + 38 * unit, top + 10 * unit, 14 * unit, Color.White, 0 );
		Shade( hud, new Rect( left + 38 * unit, top + 20 * unit, wide - 46 * unit, 8 * unit ), Color.White.WithAlpha( 0.14f ) );
		Shade( hud, new Rect( left + 38 * unit, top + 20 * unit, (wide - 46 * unit) * share, 8 * unit ), Gold.WithAlpha( 0.7f ) );
		Write( hud, mount, rank.Number < Ranks.Most ? $"{Career.Points} / {rank.From + rank.Next}" : $"{Career.Points}", left + wide - 8 * unit, top + 10 * unit, 11 * unit, Grey, 1 );
	}

	static string RankIcon( int level ) => Ranks.Get( Math.Max( 1, level ) )?.Icon;
}

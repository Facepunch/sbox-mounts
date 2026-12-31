using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// Points for a player's career, and big news about it in the middle of the screen
public sealed partial class Match
{
	/// <summary>Every player's level, which they tell by themselves.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Levels { get; set; } = new();

	sealed record Notice( string Title, string Text, string More, string Icon, string Sound, string Voice );
	const float NoticeTime = 3.2f;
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
			foreach ( var done in CountKill( gun, head ) ) Complete( done, risen );
		Promote( risen );
	}

	/// <param name="gun">What did it. The game has a name of its own for each thing under a barrel.</param>
	static Challenge[] CountKill( string gun, bool head )
	{
		var name = gun.EndsWith( "_mp" ) ? gun[..^3] : gun;
		if ( name.StartsWith( "gl_" ) ) return Career.Count( name[3..], ["gl"], false );
		if ( name.EndsWith( "_shotgun_attach" ) ) return Career.Count( name[..^15], ["shotgun"], false );
		var (plain, extra) = Kit.Split( name );
		return Career.Count( plain, Kit.ExtraList( extra ).Where( x => x is not ("gl" or "shotgun") ).ToArray(), head );
	}

	/// <summary>A challenge is done, or one step of it.</summary>
	/// <param name="risen">Gets the ranks that its points are enough for.</param>
	void Complete( Challenge done, List<Rank> risen )
	{
		var opens = string.Join( ", ", Ranks.Unlocks.Where( x => x.Task == done.Name && Ranks.CanOpen( x.Name ) ).Select( TitleOfLock ).Where( x => x is not null ).Distinct().Take( 3 ) );
		_notices.Enqueue( new( done.Title, done.About, $"+{done.Points}{(opens == "" ? "" : $"   {opens}")}", null, "mp_challenge_complete", null ) );
		risen.AddRange( Career.Earn( done.Points ) );
	}

	void Promote( List<Rank> risen )
	{
		if ( risen.Count == 0 ) return;
		var rank = risen[^1];
		var opened = string.Join( ", ", risen.SelectMany( x => Ranks.OpenedAt( x.Number ) ).Select( TitleOfLock ).Where( x => x is not null ).Distinct() );
		_notices.Enqueue( new( Words( "RANK_PROMOTED", "You've been promoted!" ), $"{rank.Title}  ({rank.Number})", opened == "" ? "" : $"Unlocked: {opened}", Career.Icon, "mp_level_up", "promoted" ) );
		Career.Save( true );
	}

	/// <summary>What the ranks and challenges open, in words.</summary>
	static string TitleOfLock( Unlock what ) => what.Type switch
	{
		"feature" => what.Name switch { "sniper" => ClassTitle( 3 ), "demolitions" => ClassTitle( 4 ), Ranks.ClassFeature => Words( "MPUI_CREATE_A_CLASS", "Create a Class" ), Ranks.ChallengeFeature => Words( "MPUI_CHALLENGES", "Challenges" ), Ranks.StreakFeature => Words( "MPUI_KILLSTREAK_REWARDS", "Killstreak Rewards" ), _ when what.Name.StartsWith( "token" ) => "one more killstreak", _ => null },
		"attachment" or "camo" when what.Name.Split( ' ' ) is { Length: 2 } parts => $"{TitleOfGun( parts[0] )} {TitleOfExtra( parts[1] )}",
		"perk" => Perks.Get( what.Name )?.Title,
		"weapon" => TitleOfGun( what.Name ),
		"title" => Titles.FirstOrDefault( x => x.Id == what.Name )?.Text,
		_ => null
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

	/// <summary>Big news in the upper middle: a reward, a challenge or a new rank.</summary>
	/// <returns>Whether there is any right now.</returns>
	bool DrawNotice( Painter hud, GameMount mount )
	{
		if ( _sinceNotice > NoticeTime || _notice is not { } notice ) return false;
		float unit = Unit, middle = Screen.Width / 2, seen = MathF.Min( 1, MathF.Min( _sinceNotice * 5, (NoticeTime - _sinceNotice) * 2 ) );
		// It comes out big and settles down
		float size = MathX.Lerp( 34, 22, MathF.Min( 1, _sinceNotice * 6 ) ) * unit;
		if ( notice.Icon is { } icon ) PictureIn( hud, icon, AtMiddle( -28, 54, 56, 56 ), Color.White.WithAlpha( seen ) );
		WriteBig( hud, mount, notice.Title, middle, 126 * unit, size, new Color( 0.95f, 0.95f, 0.75f, seen ), 0.5f );
		Write( hud, mount, notice.Text, middle, 146 * unit, 14 * unit, Color.White.WithAlpha( seen ), 0.5f );
		Write( hud, mount, notice.More, middle, 161 * unit, 12 * unit, Gold.WithAlpha( seen ), 0.5f );
		return true;
	}

	/// <summary>How far it is to the next rank, along the lower edge of the screen.</summary>
	void DrawProgress( Painter hud )
	{
		if ( Career.Rank is not { } rank ) return;
		float share = rank.Next > 0 ? Math.Clamp( (Career.Points - rank.From) / (float)rank.Next, 0, 1 ) : 1, unit = Unit, high = 10.67f * unit, top = Screen.Height - high;
		var whole = new Rect( 0, top, Screen.Width, high );
		Picture( hud, "720_xpbar_shadow", whole, Color.White );
		Shade( hud, new Rect( 0, Screen.Height - 5 * unit, Screen.Width, 4 * unit ), Color.Black.WithAlpha( 0.4f ) );
		Shade( hud, new Rect( 0, Screen.Height - 4.6f * unit, Screen.Width * share, 3.2f * unit ), new Color( 0.91f, 0.78f, 0.46f, 0.85f ) );
		Picture( hud, "720_xpbar", whole, Color.White );
	}

	/// <summary>The player's rank with how far it is to the next one.</summary>
	void DrawLevel( Painter hud, GameMount mount, float left, float top, float wide )
	{
		if ( Career.Rank is not { } rank ) return;
		float unit = Unit, share = rank.Next > 0 ? Math.Clamp( (float)(Career.Points - rank.From) / rank.Next, 0, 1 ) : 1;
		Shade( hud, new Rect( left, top, wide, 34 * unit ), Color.Black.WithAlpha( 0.62f ) );
		Picture( hud, Career.Icon, new Rect( left + 4 * unit, top + 3 * unit, 28 * unit, 28 * unit ), Color.White );
		Write( hud, mount, $"{rank.Number}  {rank.Title}", left + 38 * unit, top + 10 * unit, 14 * unit, Color.White, 0 );
		Shade( hud, new Rect( left + 38 * unit, top + 20 * unit, wide - 46 * unit, 8 * unit ), Color.White.WithAlpha( 0.14f ) );
		Shade( hud, new Rect( left + 38 * unit, top + 20 * unit, (wide - 46 * unit) * share, 8 * unit ), MenuGold.WithAlpha( 0.7f ) );
		Write( hud, mount, rank.Number < Ranks.Most ? $"{Career.Points} / {rank.From + rank.Next}" : $"{Career.Points}", left + wide - 8 * unit, top + 10 * unit, 11 * unit, Grey, 1 );
	}

}

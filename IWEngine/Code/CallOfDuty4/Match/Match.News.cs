namespace IWEngine.CallOfDuty4;

// The voice that tells everyone how it goes, and the music
public sealed partial class Match
{
	/// <summary>Seconds before the end when everyone gets to know, and when a clock begins to tick.</summary>
	const float WarnTime = 60, TickTime = 10, NewsGap = 5;
	/// <summary>Who led the last time that was told, or the best player when everyone is alone.</summary>
	Team _leader;
	bool _warned, _hurries;
	TimeUntil _nextNews;

	/// <summary>Look for something to tell, on the host.</summary>
	void TendNews()
	{
		if ( HasEnd && !_warned && Ends < WarnTime && MinutesOf( Played ) > 1 )
		{
			_warned = true;
			Tell( "timesup", (int)Ahead, !HasRounds );
		}
		if ( !_hurries && Limit > 0 && !_warned && IsTeams && Limit > 10 && Math.Max( AlliesScore, AxisScore ) >= Limit * 0.9f )
		{
			_hurries = true;
			Tell( "winning", (int)Ahead, true );
		}
		if ( !IsTeams || Limit <= 10 || Ahead == _leader || !_nextNews ) return;
		_nextNews = NewsGap;
		var (before, now) = (_leader, Ahead);
		_leader = now;
		if ( now == Team.None ) Tell( "tied", 0, false );
		// Nobody has to hear about the very first kill
		else if ( before != Team.None || AlliesScore > 0 && AxisScore > 0 ) Tell( "lead_taken", (int)now, false );
	}

	Team Ahead => AlliesScore == AxisScore ? Team.None : AlliesScore > AxisScore ? Team.Allies : Team.Axis;

	/// <summary>Everyone hears this from someone on their own side.</summary>
	/// <param name="what">What the leading side hears.</param>
	/// <param name="ahead">Which one that is.</param>
	/// <param name="music">With the music for it.</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Tell( string what, int ahead, bool music )
	{
		if ( Current is not { } match || Mount?.Sounds is not { } sounds || Application.IsDedicatedServer ) return;
		var own = match.TeamOf( MyId );
		bool leads = !match.IsTeams || (Team)ahead == own;
		if ( !leads ) what = what switch { "lead_taken" => "lead_lost", "winning" => "losing", _ => what };
		Speak( match.NationOf( MyId ), what );
		if ( music ) sounds.PlayFlat( leads ? "mp_time_running_out_winning" : "mp_time_running_out_losing" );
	}

	static void Speak( string nation, string what ) => Mount?.Sounds?.PlayFlat( $"{SoldierKind.VoiceOf( nation )}_1mc_{what}" );

	/// <summary>Everyone hears whether they won.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void AnnounceEnd() => Current?.HearEnd();

	/// <summary>Who won gets here a moment later than the call.</summary>
	async void HearEnd()
	{
		if ( Application.IsDedicatedServer ) return;
		await GameTask.DelayRealtimeSeconds( 0.4f );
		if ( Mount?.Sounds is not { } sounds ) return;
		var nation = NationOf( MyId );
		bool? wins = IsTeams ? WinnerTeam == 0 ? null : (Team)WinnerTeam == TeamOf( MyId ) : Winner == Guid.Empty ? null : Winner == MyId;
		GainBonus( wins );
		sounds.PlayFlat( wins == true ? $"mp_victory_{SoldierKind.SongOf( nation )}" : "mp_defeat" );
		await GameTask.DelayRealtimeSeconds( 1.5f );
		Speak( nation, wins switch { true => "mission_success", false => "mission_fail", _ => "draw" } );
	}

	/// <summary>What there is to do, right after the name of the game.</summary>
	async Task SayTask( string nation )
	{
		var line = Played switch { MatchMode.Domination or MatchMode.Sabotage => "capture_objs", MatchMode.Headquarters => "capture_obj", _ => TeamOf( MyId ) == Attackers ? "obj_destroy" : "obj_defend" };
		await GameTask.DelayRealtimeSeconds( 2 );
		if ( Phase == MatchPhase.Play ) Speak( nation, line );
	}

	MatchPhase _heard;
	int _ticked;

	/// <summary>What this player hears by themselves: a song and the name of the game at the start, and the clock at the end.</summary>
	void HearStart()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( Phase != _heard )
		{
			if ( Phase != MatchPhase.Play ) _heard = Phase;
			// Not before it's known who they are
			else if ( Looks.ContainsKey( MyId ) && Me.IsValid() )
			{
				_heard = Phase;
				_ticked = 0;
				var nation = NationOf( MyId );
				Mount?.Sounds?.PlayFlat( $"mp_spawn_{SoldierKind.SongOf( nation )}" );
				if ( IsExtra ) return;
				Speak( nation, Played switch { MatchMode.FreeForAll => "freeforall", MatchMode.Domination => "domination", MatchMode.SearchAndDestroy => "searchdestroy", MatchMode.Sabotage => "sabotage", MatchMode.Headquarters => "headquarters", _ => "team_deathmtch" } );
				if ( HasGoals ) _ = SayTask( nation );
			}
		}
		if ( Phase != MatchPhase.Play || !HasEnd || Ends > TickTime || Ends <= 0 ) return;
		int second = (int)MathF.Ceiling( Ends );
		if ( second == _ticked ) return;
		_ticked = second;
		Mount?.Sounds?.PlayFlat( "ui_mp_timer_countdown" );
	}
}

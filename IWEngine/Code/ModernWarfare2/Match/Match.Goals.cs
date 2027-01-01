using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// What there is to fight for besides kills, with the times and points of the game's own scripts
public sealed partial class Match
{
	const float FlagTime = 10, PlantTime = 5, DefuseTime = 5, FuseTime = 45, HoldGap = 5, FlagReturn = 30, BombReturn = 60;
	const float HqCapture = 20, HqDestroy = 10, HqStays = 60, HqGap = 6, ExtraTime = 120, RoundGap = 7;
	const float BurstReach = 512, BurstMost = 200, BurstLeast = 20;

	/// <summary>Which side attacks when only one of them does, and how many rounds have been played.</summary>
	[Sync( SyncFlags.FromHost )] int SentAttackers { get; set; }
	[Sync( SyncFlags.FromHost )] int RoundsPlayed { get; set; }
	/// <summary>A round is over, and the next one hasn't begun.</summary>
	[Sync( SyncFlags.FromHost )] bool IsBetween { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil NextRound { get; set; }
	[Sync( SyncFlags.FromHost )] int RoundWinner { get; set; }
	/// <summary>Why the last round ended, by the name of the game's words for it.</summary>
	[Sync( SyncFlags.FromHost )] string RoundReason { get; set; } = "";
	/// <summary>When the next headquarters shows up.</summary>
	[Sync( SyncFlags.FromHost )] TimeUntil HqBegins { get; set; }
	/// <summary>Those who don't come back before the next round.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Spent { get; set; } = [];

	Team Attackers => (Team)SentAttackers;
	static Team Other( Team team ) => team switch { Team.Allies => Team.Axis, Team.Axis => Team.Allies, _ => Team.None };
	bool HasRounds => HasRoundsIn( Played );
	static bool HasRoundsIn( MatchMode mode ) => mode is MatchMode.SearchAndDestroy or MatchMode.Demolition or MatchMode.CaptureTheFlag;
	bool HasGoals => Played is not (MatchMode.TeamDeathmatch or MatchMode.FreeForAll);
	/// <summary>In minutes. Rounds have their own times.</summary>
	float MinutesOf( MatchMode mode ) => mode switch { MatchMode.SearchAndDestroy => 2.5f, MatchMode.Demolition or MatchMode.CaptureTheFlag => 3, _ => TimeLimit };

	/// <summary>Who does something with their hands right now, on the host: plants or defuses a bomb.</summary>
	readonly Dictionary<Guid, Goal> _busy = [];
	readonly HashSet<string> _said = [];
	TimeUntil _nextPoints;
	TimeSince _sinceRound = 0;
	int _hqLast = -1;
	/// <summary>The bomb of Sabotage burns down a little more each time.</summary>
	float _fuseLeft = FuseTime;

	IEnumerable<Goal> Goals => Scene.GetAllComponents<Goal>().Where( x => !x.IsOff );
	Goal GoalOf( GoalKind kind ) => Goals.FirstOrDefault( x => x.Kind == kind );
	Goal CarriedBy( Guid who ) => Goals.FirstOrDefault( x => x.Carrier == who && who != Guid.Empty );
	bool IsBusyWith( Guid who ) => _busy.ContainsKey( who );

	/// <summary>The glow around the foot of a flag.</summary>
	internal string RingOf( Team owner ) => owner == Team.None ? null : SoldierKind.RingOf( NationOf( owner ) );

	void ForgetGoals()
	{
		foreach ( var goal in Scene.GetAllComponents<Goal>().ToArray() ) goal.GameObject.Destroy();
		_busy.Clear();
		_said.Clear();
	}

	/// <summary>Everything that only counts for one match, on the host.</summary>
	void ForgetRounds()
	{
		ForgetGoals();
		Spent.Clear();
		(IsBetween, RoundsPlayed, RoundWinner, RoundReason, _hqLast, _fuseLeft) = (false, 0, 0, "", -1, FuseTime);
		SentAttackers = (int)(Game.Random.Float() < 0.5f ? Team.Allies : Team.Axis);
	}

	void SetGoals()
	{
		ForgetGoals();
		_sinceRound = 0;
		_nextPoints = HoldGap;
		if ( !HasGoals || Map?.Goals is not { } marks ) return;
		IEnumerable<GoalMark> named( string name ) => marks.Where( x => x.Name == name );
		string flag( Team team ) => SoldierKind.FlagModelOf( NationOf( team ), false ) ?? "prop_flag_neutral";
		switch ( Played )
		{
			case MatchMode.Domination:
				foreach ( var mark in named( "flag_primary" ).DistinctBy( x => x.Label ).OrderBy( x => x.Label ) ) Goal.Put( Scene, GoalKind.Flag, mark, Team.None, "prop_flag_neutral" );
				break;
			case MatchMode.SearchAndDestroy:
				foreach ( var mark in named( "bombzone" ).DistinctBy( x => x.Label ).Take( 2 ) ) Goal.Put( Scene, GoalKind.Site, mark, Other( Attackers ), mark.Model );
				if ( named( "sd_bomb" ).FirstOrDefault() is { } bomb ) Goal.Put( Scene, GoalKind.Bomb, bomb, Attackers, "prop_suitcase_bomb" );
				break;
			case MatchMode.Demolition:
				foreach ( var mark in named( "bombzone" ).DistinctBy( x => x.Label ).Take( 2 ) ) Goal.Put( Scene, GoalKind.Site, mark, Other( Attackers ), mark.Model );
				break;
			case MatchMode.Sabotage:
				foreach ( var team in new[] { Team.Allies, Team.Axis } )
					if ( named( team == Team.Allies ? "sab_bomb_allies" : "sab_bomb_axis" ).FirstOrDefault() is { } mark ) Goal.Put( Scene, GoalKind.Site, mark, team, mark.Model );
				if ( named( "sab_bomb" ).FirstOrDefault() is { } own ) Goal.Put( Scene, GoalKind.Bomb, own, Team.None, "prop_suitcase_bomb" );
				break;
			case MatchMode.CaptureTheFlag:
				foreach ( var team in new[] { Team.Allies, Team.Axis } )
					if ( named( SideOf( team ) == Team.Allies ? "ctf_flag_allies" : "ctf_flag_axis" ).FirstOrDefault() is { } mark ) Goal.Put( Scene, GoalKind.Banner, mark, team, flag( team ) );
				break;
			case MatchMode.Headquarters:
				HqBegins = HqGap;
				break;
		}
	}

	/// <summary>Sides change places for some rounds: which one a team starts as.</summary>
	Team SideOf( Team team ) => Played == MatchMode.CaptureTheFlag && RoundsPlayed / 3 % 2 == 1 ? Other( team ) : team;

	/// <summary>The game's name for where someone starts, for the beginning of a round and for later.</summary>
	(string First, string Then) StartNames( Team team )
	{
		var side = SideOf( team ) == Team.Axis ? "axis" : "allies";
		var part = team == Attackers ? "attacker" : "defender";
		return Played switch
		{
			MatchMode.FreeForAll => (null, "mp_dm_spawn"),
			MatchMode.Domination => ($"mp_dom_spawn_{side}_start", "mp_dom_spawn"),
			MatchMode.SearchAndDestroy => ($"mp_sd_spawn_{part}", $"mp_sd_spawn_{part}"),
			MatchMode.Demolition => ($"mp_dd_spawn_{part}_start", $"mp_dd_spawn_{part}"),
			MatchMode.Sabotage => ($"mp_sab_spawn_{side}_start", $"mp_sab_spawn_{side}"),
			MatchMode.CaptureTheFlag => ($"mp_ctf_spawn_{side}_start", $"mp_ctf_spawn_{side}"),
			_ => ($"mp_tdm_spawn_{side}_start", "mp_tdm_spawn")
		};
	}

	/// <summary>Whether someone who died can come back right now.</summary>
	bool MayReturn( Guid who )
	{
		if ( Phase != MatchPhase.Play || IsBetween ) return Phase != MatchPhase.Play;
		if ( Spent.ContainsKey( who ) ) return false;
		// Those who hold the headquarters have to do without help
		return Played != MatchMode.Headquarters || GoalOf( GoalKind.Headquarters ) is not { Owner: not Team.None } held || held.Owner != TeamOf( who );
	}

	/// <summary>Everything about them that the host does every step.</summary>
	void TendGoals()
	{
		if ( !HasGoals ) return;
		if ( IsBetween )
		{
			if ( NextRound ) BeginRound();
			return;
		}
		var people = Places().Where( x => !IsOut( x.Id ) && Teams.ContainsKey( x.Id ) ).Select( x => (x.Id, x.At, Team: TeamOf( x.Id )) ).ToArray();
		foreach ( var id in _busy.Keys.Where( x => !people.Any( y => y.Id == x ) || !_busy[x].IsValid() || _busy[x].IsOff ).ToArray() ) _busy.Remove( id );
		foreach ( var goal in Goals.ToArray() )
			switch ( goal.Kind )
			{
				case GoalKind.Flag: TendFlag( goal, people, FlagTime ); break;
				case GoalKind.Headquarters: TendFlag( goal, people, goal.Owner == Team.None ? HqCapture : HqDestroy ); break;
				case GoalKind.Site: TendSite( goal, people ); break;
				case GoalKind.Bomb or GoalKind.Banner: TendLoad( goal, people ); break;
			}
		if ( Played == MatchMode.Headquarters ) TendHq();
		if ( Played is MatchMode.Domination or MatchMode.Headquarters && _nextPoints )
		{
			_nextPoints = HoldGap;
			foreach ( var goal in Goals.Where( x => x.Owner != Team.None ).ToArray() )
			{
				GiveTeam( goal.Owner, Played == MatchMode.Domination ? 1 : 5 );
				if ( Played != MatchMode.Headquarters ) continue;
				foreach ( var one in people.Where( x => x.Team == goal.Owner ) ) GivePoints( one.Id, 10 );
			}
		}
		if ( Phase == MatchPhase.Play && Played == MatchMode.SearchAndDestroy ) CountLiving( people );
	}

	void GiveTeam( Team team, int points )
	{
		if ( team == Team.Allies ) AlliesScore += points;
		else if ( team == Team.Axis ) AxisScore += points;
		if ( Math.Max( AlliesScore, AxisScore ) >= Limit ) Finish();
	}

	void GivePoints( Guid who, int points, string splash = null )
	{
		Scores[who] = Scores.GetValueOrDefault( who ) + points;
		if ( splash is null ) Reward( who, points );
		else Splash( who, splash, points );
	}

	// Flags that belong to whoever stands at them, and the headquarters

	void TendFlag( Goal goal, (Guid Id, Vector3 At, Team Team)[] people, float time )
	{
		var near = people.Where( x => goal.Holds( x.At ) ).ToArray();
		int allies = near.Count( x => x.Team == Team.Allies ), axis = near.Count( x => x.Team == Team.Axis );
		goal.IsStuck = allies > 0 && axis > 0;
		if ( goal.IsStuck ) return;
		var taker = allies > 0 ? Team.Allies : axis > 0 ? Team.Axis : Team.None;
		if ( taker == Team.None || taker == goal.Owner || goal.Taker != Team.None && goal.Taker != taker )
		{
			(goal.Taker, goal.Progress) = (Team.None, 0);
			return;
		}
		if ( goal.Taker == Team.None )
		{
			goal.Taker = taker;
			if ( goal.Kind == GoalKind.Flag ) TellSides( taker, $"securing_{goal.Label}", goal.Owner == Team.None ? null : $"losing_{goal.Label}" );
		}
		goal.Progress += Time.Delta * Math.Min( near.Length, 4 ) / time;
		if ( goal.Progress < 1 ) return;
		var old = goal.Owner;
		(goal.Taker, goal.Progress) = (Team.None, 0);
		if ( goal.Kind == GoalKind.Headquarters )
		{
			foreach ( var one in near ) GivePoints( one.Id, 250, old == Team.None ? "CAPTURED_HQ" : "DESTROYED_HQ" );
			if ( old == Team.None )
			{
				goal.Owner = taker;
				goal.Fires = HqStays;
				_nextPoints = 0;
				TellSides( taker, "hq_secured", "hq_captured", "mp_war_objective_taken", "mp_war_objective_lost", "MP_HQ_CAPTURED_BY", near[0].Id );
			}
			else
			{
				TellSides( taker, "hq_destroyed", "hq_offline", "mp_war_objective_taken", "mp_war_objective_lost", "MP_HQ_DESTROYED_BY", near[0].Id );
				MoveHq( goal );
			}
			return;
		}
		goal.Owner = taker;
		goal.Shows = SoldierKind.FlagModelOf( NationOf( taker ), false ) ?? goal.Shows;
		foreach ( var one in near ) GivePoints( one.Id, 150, "FLAG_CAPTURE" );
		bool all = Goals.All( x => x.Owner == taker );
		TellSides( taker, all ? "in_control" : $"secure_{goal.Label}", old == Team.None ? $"enemy_has_{goal.Label}" : all ? "control_lost" : $"lost_{goal.Label}", "mp_war_objective_taken", "mp_war_objective_lost", old == Team.None ? "MP_NEUTRAL_FLAG_CAPTURED_BY" : null, near[0].Id );
	}

	void TendHq()
	{
		if ( GoalOf( GoalKind.Headquarters ) is { } goal )
		{
			if ( goal.Owner == Team.None || !goal.Fires ) return;
			TellSides( Team.None, "hq_offline", "hq_offline" );
			MoveHq( goal );
			return;
		}
		if ( !HqBegins || Map?.Goals.Where( x => x.Name == "hq_hardpoint" ).ToArray() is not { Length: > 0 } marks ) return;
		// Never twice at the same place, and first of all somewhere in the middle
		int next = _hqLast < 0 ? Enumerable.Range( 0, marks.Length ).MinBy( x => marks[x].At.Position.Distance( MiddleOfMap.WithZ( marks[x].At.Position.z ) ) ) : (_hqLast + Game.Random.Int( 1, Math.Max( 1, marks.Length - 1 ) )) % marks.Length;
		_hqLast = next;
		Goal.Put( Scene, GoalKind.Headquarters, marks[next], Team.None, marks[next].Model );
		TellSides( Team.None, "hq_online", "hq_online", "mp_killstreak_radar", "mp_killstreak_radar", "MP_HQ_REVEALED" );
	}

	void MoveHq( Goal goal )
	{
		goal.GameObject.Destroy();
		goal.IsOff = true;
		HqBegins = HqGap;
	}

	// Bombs, and where they go

	/// <summary>Whether someone could plant or defuse at a place.</summary>
	bool CanUse( Guid who, Goal goal )
	{
		if ( goal is not { IsValid: true, Kind: GoalKind.Site, IsOff: false } || IsBetween || Phase != MatchPhase.Play || IsOut( who ) ) return false;
		var team = TeamOf( who );
		if ( goal.IsArmed ) return team == goal.Owner;
		return team != goal.Owner && team != Team.None && (Played == MatchMode.Demolition || CarriedBy( who ) is { Kind: GoalKind.Bomb } && !Goals.Any( x => x.IsArmed ));
	}

	void TendSite( Goal goal, (Guid Id, Vector3 At, Team Team)[] people )
	{
		if ( goal.IsArmed && goal.Fires )
		{
			Burst( goal );
			return;
		}
		// The first who began goes on with it
		var hands = people.Where( x => _busy.GetValueOrDefault( x.Id ) == goal && goal.Holds( x.At ) && CanUse( x.Id, goal ) ).ToArray();
		if ( hands.Length == 0 )
		{
			(goal.Progress, goal.Taker) = (0, Team.None);
			return;
		}
		var (who, _, team) = hands[0];
		goal.Taker = team;
		goal.Progress += Time.Delta / (goal.IsArmed ? DefuseTime : PlantTime);
		if ( goal.Progress < 1 ) return;
		(goal.Progress, goal.Taker) = (0, Team.None);
		_busy.Remove( who );
		if ( goal.IsArmed )
		{
			goal.IsArmed = false;
			if ( Played == MatchMode.Sabotage ) _fuseLeft = MathF.Max( 5, goal.Fires );
			GivePoints( who, Played == MatchMode.Sabotage ? 150 : 100, "BOMB_DEFUSED" );
			Did( who, "ch_hero" );
			TellSides( team, "bomb_defused", "bomb_defused", "mp_war_objective_taken", "mp_war_objective_lost", "MP_EXPLOSIVES_DEFUSED_BY", who );
			if ( Played == MatchMode.SearchAndDestroy ) EndRound( team, "MP_BOMB_DEFUSED" );
			else if ( Played == MatchMode.Sabotage && Scene.GetAllComponents<Goal>().FirstOrDefault( x => x.Kind == GoalKind.Bomb ) is { } bomb )
			{
				(bomb.IsOff, bomb.Carrier, bomb.IsHome) = (false, Guid.Empty, false);
				bomb.WorldPosition = goal.WorldPosition + goal.WorldRotation.Forward * 40;
				bomb.Returns = BombReturn;
			}
			RunClock();
			return;
		}
		(goal.IsArmed, goal.Fires, goal.ArmedBy) = (true, Played == MatchMode.Sabotage ? _fuseLeft : FuseTime, who);
		if ( CarriedBy( who ) is { Kind: GoalKind.Bomb } used ) (used.Carrier, used.IsOff) = (Guid.Empty, true);
		GivePoints( who, Played == MatchMode.Sabotage ? 200 : 100, "BOMB_PLANTED" );
		Did( who, "ch_saboteur" );
		TellSides( team, "bomb_planted", "bomb_planted", "mp_war_objective_taken", "mp_war_objective_lost", "MP_EXPLOSIVES_PLANTED_BY", who );
		RunClock();
	}

	/// <summary>The time of the match stands still while a bomb burns down.</summary>
	float? _stopped;

	void RunClock()
	{
		bool burns = Goals.Any( x => x.IsArmed );
		if ( burns && HasEnd ) (_stopped, HasEnd) = (Ends, false);
		else if ( !burns && _stopped is { } left ) (Ends, HasEnd, _stopped) = (left, true, null);
	}

	void Burst( Goal goal )
	{
		(goal.IsArmed, goal.IsOff) = (false, true);
		var by = goal.ArmedBy;
		var team = Other( goal.Owner );
		ShowBurst( goal.WorldPosition );
		Blasts.Hurt( BurstReach, BurstMost, BurstLeast, goal.WorldPosition + Vector3.Up * 24, goal.GameObject, BodyOf( by ), goal.GameObject, BurstMost );
		GivePoints( by, Played == MatchMode.Sabotage ? 1000 : 100 );
		RunClock();
		if ( Phase != MatchPhase.Play || IsBetween ) return;
		if ( Played == MatchMode.Sabotage )
		{
			GiveTeam( team, 1 );
			if ( Phase == MatchPhase.Play ) Finish();
		}
		else if ( Played == MatchMode.Demolition && Goals.Any( x => x.Kind == GoalKind.Site ) )
		{
			if ( HasEnd ) Ends = Ends + ExtraTime;
			else if ( _stopped is { } left ) _stopped = left + ExtraTime;
			TellSides( team, "encourage_win", "encourage_lost", null, null, "SPLASHES_TIME_ADDED_DESC" );
		}
		else EndRound( team, "MP_TARGET_DESTROYED" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBurst( Vector3 at )
	{
		if ( Application.IsDedicatedServer || Mount?.Sounds is not { } sounds ) return;
		sounds.PlayAt( "exp_suitcase_bomb_main", at );
		Effects.Play( Scene, new[] { "explosions/tanker_explosion", "explosions/propane_large_exp_fireball", "explosions/clusterbomb" }.FirstOrDefault( Effects.Has ) ?? "", at, Vector3.Up );
	}

	// What people carry around: a bomb, or the flag of the others

	void TendLoad( Goal goal, (Guid Id, Vector3 At, Team Team)[] people )
	{
		if ( goal.Carrier != Guid.Empty )
		{
			var who = people.FirstOrDefault( x => x.Id == goal.Carrier );
			if ( who.Id == Guid.Empty )
			{
				Drop( goal );
				return;
			}
			var state = StateOf( who.Id );
			goal.WorldTransform = new Transform( who.At + Vector3.Up * (goal.Kind == GoalKind.Banner ? 8 : 34) - Rotation.FromYaw( state?.Eyes.yaw ?? 0 ).Forward * 11, Rotation.FromYaw( state?.Eyes.yaw ?? 0 ) );
			if ( goal.Kind == GoalKind.Banner ) Bank( goal, who );
			return;
		}
		if ( !goal.IsHome && goal.Returns )
		{
			goal.GoHome();
			if ( goal.Kind == GoalKind.Banner ) TellSides( goal.Owner, "ourflag_return", "enemyflag_return", "mp_obj_returned", "mp_obj_returned" );
			return;
		}
		foreach ( var one in people )
		{
			if ( !goal.Holds( one.At ) || CarriedBy( one.Id ) is not null ) continue;
			if ( goal.Kind == GoalKind.Bomb )
			{
				if ( Played == MatchMode.SearchAndDestroy && one.Team != Attackers ) continue;
				(goal.Carrier, goal.IsHome) = (one.Id, false);
				if ( Played == MatchMode.Sabotage ) goal.Owner = one.Team;
				TellSides( one.Team, "bomb_taken", Played == MatchMode.Sabotage ? "bomb_lost" : null, "mp_suitcase_pickup", Played == MatchMode.Sabotage ? "mp_war_objective_lost" : null, "MP_YOUR_TEAM_HAS_RECOVERED_THE_BOMB" );
				return;
			}
			if ( one.Team == goal.Owner )
			{
				if ( goal.IsHome ) continue;
				goal.GoHome();
				GivePoints( one.Id, 50, "FLAG_RETURN" );
				TellSides( one.Team, "ourflag_return", "enemyflag_return", "mp_obj_returned", "mp_obj_returned", "MP_FLAG_RETURNED_BY", one.Id );
				return;
			}
			(goal.Carrier, goal.IsHome) = (one.Id, false);
			GivePoints( one.Id, 50, "FLAG_PICKUP" );
			TellSides( one.Team, "enemyflag", "ourflag", "mp_obj_taken", "mp_enemy_obj_taken", "MP_ENEMY_FLAG_TAKEN_BY", one.Id );
			return;
		}
	}

	/// <summary>Someone has the flag of the others with them, which has to get to their own.</summary>
	void Bank( Goal goal, (Guid Id, Vector3 At, Team Team) who )
	{
		if ( Goals.FirstOrDefault( x => x.Kind == GoalKind.Banner && x.Owner == who.Team ) is not { IsHome: true } own || !own.Holds( who.At ) ) return;
		goal.GoHome();
		GivePoints( who.Id, 250, "FLAG_CAPTURED" );
		TellSides( who.Team, "enemyflag_capt", "ourflag_capt", "mp_obj_captured", "mp_enemy_obj_captured", "MP_ENEMY_FLAG_CAPTURED_BY", who.Id );
		EndRound( who.Team, "MP_ENEMY_FLAG_CAPTURED" );
	}

	void Drop( Goal goal )
	{
		var team = goal.Kind == GoalKind.Banner ? Other( goal.Owner ) : TeamOf( goal.Carrier );
		goal.Carrier = Guid.Empty;
		goal.Returns = goal.Kind == GoalKind.Banner ? FlagReturn : BombReturn;
		var ground = Scene.Trace.Ray( goal.WorldPosition, goal.WorldPosition + Vector3.Down * 2000 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) goal.WorldTransform = new Transform( ground.HitPosition, Rotation.FromYaw( goal.WorldRotation.Yaw() ) );
		if ( goal.Kind == GoalKind.Banner ) TellSides( team, "enemyflag_drop", "ourflag_drop", "mp_war_objective_lost", null );
		else
		{
			if ( Played == MatchMode.Sabotage ) goal.Owner = Team.None;
			TellSides( team, null, null, "mp_war_objective_lost", null, "MP_BOMB_HAS_BEEN_DROPPED" );
		}
	}

	// Rounds

	void CountLiving( (Guid Id, Vector3 At, Team Team)[] people )
	{
		if ( _sinceRound < 6 ) return;
		int left( Team team ) => people.Count( x => x.Team == team ) + Downs.Keys.Count( x => TeamOf( x ) == team );
		bool plays( Team team ) => Teams.Any( x => (Team)x.Value == team );
		var (attackers, defenders) = (left( Attackers ), left( Other( Attackers ) ));
		foreach ( var team in new[] { Team.Allies, Team.Axis } )
			if ( left( team ) == 1 && Teams.Count( x => (Team)x.Value == team ) > 1 && people.FirstOrDefault( x => x.Team == team ) is { Id: var last } && last != Guid.Empty && _said.Add( $"last {team}" ) )
			{
				Did( last, "ch_lastmanstanding" );
				SpeakTo( last, "last_one" );
			}
		if ( defenders == 0 && plays( Other( Attackers ) ) ) EndRound( Attackers, "MP_ENEMIES_ELIMINATED" );
		else if ( attackers == 0 && plays( Attackers ) && !Goals.Any( x => x.IsArmed ) ) EndRound( Other( Attackers ), "MP_ENEMIES_ELIMINATED" );
	}

	/// <summary>The time of a round or of the whole match is up.</summary>
	void RunOut()
	{
		if ( !HasRounds || IsBetween )
		{
			if ( !IsBetween ) Finish();
			return;
		}
		EndRound( Played == MatchMode.CaptureTheFlag ? Team.None : Other( Attackers ), "MP_TIME_LIMIT_REACHED" );
	}

	void EndRound( Team winner, string reason )
	{
		if ( IsBetween || Phase != MatchPhase.Play ) return;
		RoundsPlayed++;
		(RoundWinner, RoundReason, _stopped) = ((int)winner, reason, null);
		HasEnd = false;
		GiveTeam( winner, 1 );
		// Nobody has to play on forever when it always ends in a tie
		if ( Phase == MatchPhase.Play && RoundsPlayed >= Limit * 2 + 1 ) Finish();
		if ( Phase != MatchPhase.Play ) return;
		(IsBetween, NextRound) = (true, RoundGap);
		if ( winner != Team.None ) TellSides( winner, "objective_comp", "objective_lost" );
	}

	void BeginRound()
	{
		IsBetween = false;
		Spent.Clear();
		int each = Played == MatchMode.Demolition ? 1 : 3;
		if ( Played != MatchMode.CaptureTheFlag && RoundsPlayed % each == 0 ) SentAttackers = (int)Other( Attackers );
		foreach ( var thing in Scene.GetAllComponents<Loot>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<Marker>().Select( x => x.GameObject ) ).Concat( Scene.GetAllComponents<Charge>().Select( x => x.GameObject ) ).ToArray() ) thing.Destroy();
		foreach ( var craft in Scene.GetAllComponents<SupportCraft>().ToArray() ) craft.GameObject.Destroy();
		SetGoals();
		// Everyone starts over, the living too
		foreach ( var entry in _entries.Values ) (entry.Body, entry.Start) = (null, null);
		foreach ( var bot in _bots.Values )
		{
			if ( bot.Soldier.IsValid() ) bot.Soldier.GameObject.Destroy();
			(bot.Soldier, bot.Back) = (null, 0);
		}
		(HasEnd, Ends) = (MinutesOf( Played ) > 0, MinutesOf( Played ) * 60);
		(_warned, _hurries) = (false, false);
		TellRound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellRound()
	{
		// Heard again like at the start
		if ( Current is { } match ) match._heard = MatchPhase.Off;
	}

	/// <summary>Someone died while there was something to fight for, on the host.</summary>
	void CountForGoals( Guid by, Guid victim, Vector3 at, bool counts )
	{
		if ( !HasGoals ) return;
		if ( Played == MatchMode.SearchAndDestroy ) Spent[victim] = 1;
		var (load, hands) = (CarriedBy( victim ), _busy.GetValueOrDefault( victim ));
		_busy.Remove( victim );
		if ( load is not null ) Drop( load );
		if ( !counts ) return;
		if ( load is { Kind: GoalKind.Bomb } )
		{
			Splash( by, "KILLED_CARRIER", 50 );
			Did( by, "ch_bombdown" );
		}
		else if ( load is not null ) GivePoints( by, 50 );
		if ( hands.IsValid() ) Did( by, hands.IsArmed ? "ch_bombdefender" : "ch_bombplanter" );
		var from = PlaceOf( by );
		if ( Goals.FirstOrDefault( x => x.Kind is GoalKind.Flag or GoalKind.Headquarters or GoalKind.Banner && x.IsHome && x.Owner != Team.None && (x.Holds( at ) || from is { } own && x.Holds( own )) ) is not { } near ) return;
		bool defends = near.Owner == TeamOf( by );
		GivePoints( by, Played switch { MatchMode.Headquarters => 10, MatchMode.CaptureTheFlag => 100, _ => 50 }, defends ? "FLAG_DEFEND" : "FLAG_ASSAULT" );
	}

	/// <summary>Each side hears its own news, with a line of text that can name someone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellSides( int mine, string own, string others, string ownSound, string otherSound, string text, Guid who )
	{
		if ( Application.IsDedicatedServer || Current is not { } match || Mount?.Sounds is not { } sounds ) return;
		bool ours = match.TeamOf( MyId ) == (Team)mine;
		if ( (ours ? own : others) is { } line ) Speak( match.NationOf( MyId ), line );
		if ( (ours ? ownSound : otherSound) is { } sound ) sounds.PlayFlat( sound );
		if ( text is null || !ours && text == "MP_YOUR_TEAM_HAS_RECOVERED_THE_BOMB" ) return;
		if ( !ours ) text = text switch { "MP_ENEMY_FLAG_TAKEN_BY" => "MP_FLAG_TAKEN_BY", "MP_ENEMY_FLAG_CAPTURED_BY" => "MP_FLAG_CAPTURED_BY", _ => text };
		var words = Words( text, "" );
		if ( words != "" ) match._messages.Add( (words.Replace( "&&1", who == Guid.Empty ? "" : match.NameOf( who ) ), (Team)mine == Team.None ? Color.White : ours ? AlliesColor : AxisColor, 0) );
	}

	static void TellSides( Team mine, string own, string others, string ownSound = null, string otherSound = null, string text = null, Guid who = default ) => TellSides( (int)mine, own, others, ownSound, otherSound, text, who );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void SpeakTo( Guid who, string line )
	{
		if ( who == MyId && Current is { } match ) Speak( match.NationOf( MyId ), line );
	}

	// Soldiers who play by themselves

	/// <summary>Where a soldier should go for the sake of the match, or null when fighting is all there is to do.</summary>
	Vector3? GoalFor( EnemySoldier soldier )
	{
		if ( !HasGoals ) return null;
		var (id, team) = (soldier.Fighter, TeamOf( soldier.Fighter ));
		var all = Goals.ToArray();
		if ( all.Length == 0 ) return null;
		// Each has their own idea of what matters, or they would all be at the same place
		int own = Math.Abs( id.GetHashCode() );
		Vector3 around( Goal goal, float far ) => goal.WorldPosition + Vector3.Random.WithZ( 0 ) * far;
		if ( all.FirstOrDefault( x => x.IsArmed ) is { } armed ) return around( armed, armed.Owner == team && own % 2 == 0 ? 20 : 300 );
		if ( CarriedBy( id ) is { } load )
		{
			var to = load.Kind == GoalKind.Banner ? all.FirstOrDefault( x => x.Kind == GoalKind.Banner && x.Owner == team ) : Played == MatchMode.Sabotage ? all.FirstOrDefault( x => x.Kind == GoalKind.Site && x.Owner != team ) : all.Where( x => x.Kind == GoalKind.Site ).ElementAtOrDefault( RoundsPlayed % 2 );
			return to is null ? null : around( to, 15 );
		}
		switch ( Played )
		{
			case MatchMode.Domination or MatchMode.Headquarters:
				if ( all.FirstOrDefault( x => x.Owner != team && x.Holds( soldier.WorldPosition ) ) is { } here ) return around( here, 90 );
				if ( Game.Random.Float() < 0.25f ) return null;
				var wanted = all.Where( x => x.Owner != team ).OrderBy( x => x.WorldPosition.Distance( soldier.WorldPosition ) * (1 + (own + x.Id.GetHashCode() & 3) * 0.4f) ).FirstOrDefault();
				return around( wanted ?? all[own % all.Length], wanted is null ? 350 : 80 );
			case MatchMode.SearchAndDestroy when team == Attackers:
				return all.FirstOrDefault( x => x.Kind == GoalKind.Bomb && x.Carrier == Guid.Empty ) is { } lies && own % 3 != 2 ? around( lies, 10 ) : all.Where( x => x.Kind == GoalKind.Site ).ElementAtOrDefault( RoundsPlayed % 2 ) is { } site ? around( site, 400 ) : null;
			case MatchMode.SearchAndDestroy:
				return all.Where( x => x.Kind == GoalKind.Site ).ElementAtOrDefault( own % 2 ) is { } mine ? around( mine, 380 ) : null;
			case MatchMode.Demolition:
				var sites = all.Where( x => x.Kind == GoalKind.Site ).ToArray();
				return sites.Length == 0 ? null : around( sites[own % sites.Length], team == Attackers ? 15 : 380 );
			default:
				var free = all.FirstOrDefault( x => x.Carrier == Guid.Empty && (x.Kind == GoalKind.Bomb || x.Kind == GoalKind.Banner && (x.Owner != team || !x.IsHome)) );
				var enemy = all.FirstOrDefault( x => x.Carrier != Guid.Empty );
				if ( own % 4 == 3 && all.FirstOrDefault( x => x.Kind is GoalKind.Banner or GoalKind.Site && x.Owner == team ) is { } home ) return around( home, 350 );
				return (free ?? enemy) is { } to2 ? around( to2, free is null ? 160 : 10 ) : null;
		}
	}

	/// <summary>What a soldier is taking by standing there, or null.</summary>
	internal Goal Holding( EnemySoldier soldier ) => soldier.Fighter == Guid.Empty || Played is not (MatchMode.Domination or MatchMode.Headquarters) ? null
		: Goals.FirstOrDefault( x => x.Owner != TeamOf( soldier.Fighter ) && x.Holds( soldier.WorldPosition ) );

	/// <summary>Whether a soldier has his hands full, which begins when he stands at the right place with nobody to fight.</summary>
	internal bool Works( EnemySoldier soldier, bool fights )
	{
		var id = soldier.Fighter;
		if ( id == Guid.Empty || !HasGoals ) return false;
		if ( fights )
		{
			_busy.Remove( id );
			return false;
		}
		if ( _busy.TryGetValue( id, out var now ) ) return now.IsValid() && CanUse( id, now );
		if ( Goals.FirstOrDefault( x => x.Kind == GoalKind.Site && x.Holds( soldier.WorldPosition ) && CanUse( id, x ) && !_busy.ContainsValue( x ) ) is not { } goal ) return false;
		_busy[id] = goal;
		return true;
	}

	// The player's own hands and eyes

	Goal _uses;

	/// <returns>Whether the key is for that right now.</returns>
	bool ReadGoal( PlayerController me )
	{
		var goal = HasGoals && !IsDown( me ) ? Goals.FirstOrDefault( x => x.Kind == GoalKind.Site && x.Holds( me.WorldPosition ) && CanUse( MyId, x ) ) : null;
		bool holds = goal is not null && (Input.Down( UseKey ) || Input.Down( "use" ));
		var now = holds ? goal : null;
		if ( now != _uses )
		{
			_uses = now;
			AskUse( now );
			if ( now is not null ) Mount?.Sounds?.PlayFlat( now.IsArmed ? "weap_suitcase_defuse_plr" : "weap_suitcase_button_press_plr" );
		}
		// Both hands are busy
		if ( now is not null ) foreach ( var action in new[] { "attack1", "attack2", "reload", "jump", "run", "forward", "backward", "left", "right" } ) Input.SetAction( action, false );
		if ( now is not null ) Input.AnalogMove = Vector3.Zero;
		return goal is not null;
	}

	[Rpc.Host]
	static void AskUse( Goal goal )
	{
		var who = Rpc.Caller?.Id ?? MyId;
		if ( Current is not { } match ) return;
		if ( goal.IsValid() && match.CanUse( who, goal ) ) match._busy[who] = goal;
		else match._busy.Remove( who );
	}

	/// <summary>Those who are out can't press anything to come back.</summary>
	void HoldDead()
	{
		if ( Phase != MatchPhase.Play || Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) || Replay.FindObserver( Scene ) is not { } observer ) return;
		if ( !MayReturn( MyId ) )
		{
			_wasHeld = true;
			Replay.SetClock( observer, 0 );
			Input.SetAction( "attack1", false );
			Input.SetAction( "jump", false );
		}
		else if ( _wasHeld )
		{
			_wasHeld = false;
			Replay.SetClock( observer, 10 );
		}
	}
	bool _wasHeld;

	/// <summary>The picture for something from where one side stands, by the game's own names.</summary>
	string IconOf( Goal goal, Team team )
	{
		bool own = goal.Owner == team;
		var label = goal.Label == "" ? "" : $"_{goal.Label}";
		switch ( goal.Kind )
		{
			case GoalKind.Flag or GoalKind.Headquarters: return goal.Owner == Team.None ? $"waypoint_captureneutral{label}" : own ? $"waypoint_defend{label}" : $"waypoint_capture{label}";
			case GoalKind.Site when goal.IsArmed: return own ? $"waypoint_defuse{label}" : $"waypoint_defend{label}";
			case GoalKind.Site:
				if ( Played == MatchMode.Sabotage && (GoalOf( GoalKind.Bomb )?.Carrier ?? Guid.Empty) == Guid.Empty ) return null;
				return own ? $"waypoint_defend{label}" : $"waypoint_target{label}";
			case GoalKind.Bomb:
				if ( goal.Carrier == MyId ) return null;
				if ( Played == MatchMode.SearchAndDestroy ) return team != Attackers ? null : goal.Carrier == Guid.Empty ? "waypoint_bomb" : "waypoint_escort";
				return goal.Carrier == Guid.Empty ? "waypoint_bomb" : own ? "waypoint_escort" : "waypoint_kill";
			default:
				if ( goal.Carrier == MyId ) return null;
				if ( goal.Carrier != Guid.Empty ) return own ? "waypoint_kill" : "waypoint_escort";
				return own ? goal.IsHome ? "waypoint_defend_flag" : "waypoint_return_flag" : "waypoint_capture_flag";
		}
	}

	/// <summary>Seen through walls, and at the edge of the screen when they are somewhere else.</summary>
	void DrawGoals( Painter hud, GameMount mount, PlayerController me )
	{
		if ( !HasGoals || !IsTeams ) return;
		var (team, camera) = (TeamOf( MyId ), Scene.Camera);
		float unit = Unit, size = 26 * unit, edge = 40 * unit;
		foreach ( var goal in Goals )
		{
			if ( IconOf( goal, team ) is not { } icon ) continue;
			var at = goal.WorldPosition + Vector3.Up * (goal.Kind is GoalKind.Flag or GoalKind.Banner && goal.IsHome ? 110 : 62);
			var way = at - camera.WorldPosition;
			bool ahead = Vector3.Dot( way, camera.WorldRotation.Forward ) > 10;
			Vector2 spot;
			if ( ahead ) spot = camera.PointToScreenPixels( at );
			else
			{
				float side = Vector3.Dot( way, camera.WorldRotation.Right );
				spot = new( side > 0 ? Screen.Width : 0, Screen.Height * 0.55f );
			}
			spot = new( Math.Clamp( spot.x, edge, Screen.Width - edge ), Math.Clamp( spot.y, edge * 1.5f, Screen.Height - edge * 3 ) );
			// Not in the way of what someone aims at
			float seen = MathX.Lerp( 0.25f, 0.85f, MathF.Min( 1, spot.Distance( Screen.Size / 2 ) / (90 * unit) ) );
			if ( goal.Taker != Team.None ) seen *= 0.6f + 0.4f * MathF.Sin( Time.Now * 8 );
			Picture( hud, icon, new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White.WithAlpha( seen ) );
			if ( goal.IsArmed ) Write( hud, mount, Clock( MathF.Max( 0, goal.Fires ) ), spot.x, spot.y + 20 * unit, 13 * unit, AxisColor, 0.5f );
		}
		var held = Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F";
		void show( Painter hud, string text, float? share, Color? color = null )
		{
			Write( hud, mount, text, Screen.Width / 2, 318 * unit, 14 * unit, color ?? Color.White, 0.5f );
			if ( share is { } much ) DrawGauge( hud, much, 328 );
		}
		if ( Goals.FirstOrDefault( x => x.Kind == GoalKind.Site && x.Holds( me.WorldPosition ) && CanUse( MyId, x ) ) is { } site )
		{
			if ( _uses == site ) show( hud, site.IsArmed ? Words( "MP_DEFUSING_EXPLOSIVE", "Defusing..." ) : Words( "MP_PLANTING_EXPLOSIVE", "Planting..." ), site.Progress );
			else show( hud, $"Press and hold [{held}] to {(site.IsArmed ? "defuse" : "plant")} the explosives", null );
		}
		else if ( Goals.FirstOrDefault( x => x.Kind is GoalKind.Flag or GoalKind.Headquarters && x.Holds( me.WorldPosition ) ) is { } flag )
		{
			bool hq = flag.Kind == GoalKind.Headquarters;
			if ( flag.IsStuck ) show( hud, "Contested", flag.Progress, MenuGold );
			else if ( flag.Taker == team ) show( hud, hq ? flag.Owner == Team.None ? Words( "MP_CAPTURING_HQ", "Capturing HQ..." ) : Words( "MP_DESTROYING_HQ", "Destroying HQ..." ) : Words( "MP_CAPTURING_FLAG", "Capturing Flag" ), flag.Progress );
			else if ( flag.Taker != Team.None ) show( hud, hq ? Words( "MP_LOSING_HQ", "Losing HQ!" ) : Words( "MP_LOSING_FLAG", "Losing Flag!" ), flag.Progress, AxisColor );
		}
		if ( CarriedBy( MyId ) is { } load ) Picture( hud, load.Kind == GoalKind.Bomb ? "hud_suitcase_bomb" : "waypoint_flag_enemy", new Rect( Screen.Width - 50 * unit, FromFoot( -190 ), 38 * unit, 38 * unit ), Color.White );
		if ( Played != MatchMode.Headquarters ) return;
		var hold = GoalOf( GoalKind.Headquarters );
		var note = hold is null ? Words( "MP_HQ_AVAILABLE_IN", "HQ online in: &&1" ).Replace( "&&1", Clock( MathF.Max( 0, HqBegins ) ) ) : hold.Owner == Team.None ? null : Words( hold.Owner == team ? "MP_HQ_REINFORCEMENTS_IN" : "MP_HQ_DESPAWN_IN", "HQ offline in: &&1" ).Replace( "&&1", Clock( MathF.Max( 0, hold.Fires ) ) );
		if ( note is not null ) Write( hud, mount, note, (MapLeft + HudSide) * unit, (MapTop + MapSize + 18) * unit, 13 * unit, Color.White, 0 );
	}

	/// <summary>How a round ended, while everyone waits for the next.</summary>
	void DrawRound( Painter hud, GameMount mount )
	{
		if ( !IsBetween ) return;
		var team = TeamOf( MyId );
		var (text, color) = RoundWinner == 0 ? (Words( "MP_ROUND_DRAW", "Round Draw" ), Color.White) : (Team)RoundWinner == team ? (Words( "MP_ROUND_WIN", "Round Win" ), OwnBar) : (Words( "MP_ROUND_LOSS", "Round Loss" ), OtherBar);
		WriteBig( hud, mount, text, Screen.Width / 2, 120 * Unit, 34 * Unit, color, 0.5f );
		Write( hud, mount, ReasonOf( RoundReason ), Screen.Width / 2, 146 * Unit, 15 * Unit, Color.White, 0.5f );
		Write( hud, mount, $"{AlliesOr( team )} - {AlliesOr( Other( team ) )}", Screen.Width / 2, 172 * Unit, 26 * Unit, Color.White, 0.5f );
		Write( hud, mount, $"Next round in {MathF.Ceiling( MathF.Max( 0, NextRound ) ):0}", Screen.Width / 2, 196 * Unit, 14 * Unit, Dim, 0.5f );
	}

	int AlliesOr( Team team ) => team == Team.Axis ? AxisScore : AlliesScore;

	static string ReasonOf( string key ) => key switch
	{
		"MP_ENEMIES_ELIMINATED" => "One side was eliminated",
		"MP_TIME_LIMIT_REACHED" => Words( key, "Time limit reached" ),
		"MP_TARGET_DESTROYED" => Words( key, "Target destroyed" ),
		_ => Words( key, "" )
	};
}

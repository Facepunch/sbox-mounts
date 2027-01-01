namespace IWEngine.CallOfDuty;

/// <summary>Domination, from United Offensive: flags all over the map, and whoever has all of them wins the round.</summary>
sealed class DominationRules : ModeRules
{
	const float UsualTime = 10, WaveTime = 10, RestTime = 6;

	public override string Title => "Domination";
	public override string About => "Capture flags by standing next to them. Whoever has all of them wins the round.";
	public override string[] Kinds => ["flag_cap", "dom"];
	public override int Limit => 3;
	public override bool Fits( MapKind map ) => map.IsNewer;

	TimeUntil _wave, _again;
	bool _rests;
	readonly HashSet<Goal> _warned = [];

	public override Transform[] StartsOf( Guid id, Team team )
	{
		var name = team == Team.Axis ? "mp_uo_spawn_axis" : "mp_uo_spawn_allies";
		// Also next to flags that they have
		var groups = Goals.Where( x => x.IsValid() && x.Owner == team ).Select( x => x.Thing.Target ).ToHashSet();
		var near = Things.Where( x => x.Class?.StartsWith( name ) == true && groups.Contains( x.Name ) ).Select( x => x.At ).ToArray();
		return near.Length > 0 ? near : Named( name );
	}

	/// <summary>All that come back do so together.</summary>
	public override float? BackIn( Guid id ) => MathF.Max( 1, _wave );

	public override void Start()
	{
		(_rests, _wave) = (false, WaveTime);
		_warned.Clear();
		for ( int i = 1; i < 10; i++ )
		{
			if ( Things.FirstOrDefault( x => x.Name == $"flag{i}" && x.Blocks.Length > 0 ) is not { } area || Find( $"flag{i}_neutral" ) is not { } pole ) continue;
			var flag = Put( Match.Text( $"GMI_DOM_FLAG{i}_{(Map.Map == "mp_uo_stanjel" ? "mp_stanjel" : Map.Map).ToUpperInvariant()}" ) is { Length: > 0 } title ? title : $"Flag {i}", pole.At, pole.Model, area );
			flag.Reach = 0;
			Look( flag );
		}
		Match.Tell( Team.Allies, Match.Text( "GMI_DOM_OBJ_ALLIES" ) );
		Match.Tell( Team.Axis, Match.Text( "GMI_DOM_OBJ_AXIS" ) );
	}

	void Look( Goal flag )
	{
		int number = flag.Thing.Name[4] - '0';
		flag.ModelName = Find( $"flag{number}_{(flag.Owner == Team.None ? "neutral" : NameOf( flag.Owner ).ToLowerInvariant())}" )?.Model;
		flag.SetIcon( flag.Owner == Team.None ? "gfx/hud/hud@objective_gray" : $"gfx/hud/hud@objective_{Match.NationOf( flag.Owner )}" );
		flag.RowIcon = $"gfx/hud/hud@dom_{(flag.Owner == Team.None ? "n" : Letter( flag.Owner ))}";
	}

	public override void Tick()
	{
		if ( _wave )
		{
			_wave = WaveTime;
			Match.BringBack();
		}
		if ( _rests )
		{
			if ( !_again ) return;
			Clear();
			Start();
			Match.StartOver();
			return;
		}
		var people = Match.People().Where( x => !x.Drives ).ToArray();
		foreach ( var flag in Goals.ToArray() )
		{
			var near = people.Where( x => flag.Thing.Holds( x.At + Vector3.Up * 8 ) ).ToArray();
			int allies = near.Count( x => x.Team == Team.Allies ), axis = near.Length - allies;
			var team = allies > 0 && axis == 0 ? Team.Allies : axis > 0 && allies == 0 ? Team.Axis : Team.None;
			if ( team == Team.None || team == flag.Owner || flag.WorkingTeam != 0 && flag.WorkingTeam != (int)team )
			{
				if ( flag.WorkingTeam != 0 ) (flag.Loop, _) = (null, _warned.Remove( flag ));
				flag.StopWork();
				continue;
			}
			if ( _warned.Add( flag ) )
			{
				flag.Loop = "start_flag_capture";
				if ( flag.Owner != Team.None ) Match.Speak( flag.Owner, "losing_ground" );
			}
			(flag.WorkingTeam, flag.Work) = ((int)team, Match.Text( "GMI_DOM_CAPTURING_FLAG" ));
			float time = GameTime( flag.Thing["script_timer"] );
			flag.Progress += Time.Delta / time * (1 + (near.Length - 1) * 0.5f);
			if ( flag.Progress < 1 ) continue;
			Capture( flag, team, near );
			if ( _rests || !Match.IsPlaying ) return;
		}
	}

	static float GameTime( string text ) => Formats.GameWorld.Number( text, UsualTime ) is > 0 and var time ? time : UsualTime;

	void Capture( Goal flag, Team team, Match.Person[] by )
	{
		var before = flag.Owner;
		flag.StopWork();
		(flag.Owner, flag.Loop) = (team, null);
		_warned.Remove( flag );
		Look( flag );
		foreach ( var one in by ) Match.Award( one.Id, 3 );
		var title = flag.GameObject.Name;
		Match.Tell( Team.None, by.Length == 1 ? $"{Match.Text( $"GMI_DOM_{NameOf( team )}_CAP_FLAG_SOLO", Match.NameOf( by[0].Id ) )} {title}" : $"The {(team == Team.Axis ? "Axis" : "Allies")} captured {title}" );
		Match.Speak( team, before == Team.None ? "area_secured" : "ground_taken" );
		if ( before != Team.None ) Match.Speak( before, "lost_ground" );
		if ( Goals.Any( x => x.IsValid() && x.Owner != team ) ) return;
		Match.Tell( Team.None, Match.Text( team == Team.Axis ? "GMI_DOM_AXISMISSIONACCOMPLISHED" : "GMI_DOM_ALLIEDMISSIONACCOMPLISHED" ), team == Team.Axis ? "MP_announcer_axis_win" : "MP_announcer_allies_win" );
		(_rests, _again) = (true, RestTime);
		Match.AwardTeam( team, 1 );
	}

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		var wanted = Goals.Where( x => x.IsValid() && x.Owner != team ).ToArray();
		if ( wanted.Length == 0 ) return null;
		var (here, near) = (wanted.FirstOrDefault( x => x.Thing.Holds( at + Vector3.Up * 8 ) ), wanted.OrderBy( x => x.WorldPosition.Distance( at ) ).ToArray());
		// Stay until it's done
		if ( here is not null ) return at + Vector3.Random.WithZ( 0 ) * 24;
		return Within( near[LuckOf( id, 3 ) == 0 && near.Length > 1 ? 1 : 0].Thing );
	}
}

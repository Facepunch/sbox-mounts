namespace IWEngine.CallOfDuty;

/// <summary>Headquarters: a radio appears somewhere, whoever holds it gets points, and the dead come back all together.</summary>
sealed class HeadquartersRules : ModeRules
{
	const float Radius = 120, HighReach = 50, CaptureTime = 10, DestroyTime = 8, FirstWait = 30, WaveTime = 45, GraceTime = 5;
	const int MostHeld = 6;
	const string Free = "objective_german_field_radio_notsolid", Held = "german_field_radio_notsolid", NoIcon = "gfx/hud/objective", SoonIcon = "gfx/hud/hud@objective_bel";

	public override string Title => "Headquarters";
	public override string About => "Capture the radio by standing next to it, then defend it for points. The dead come back every 45 seconds.";
	public override string[] Kinds => ["tdm", "hq"];
	public override int Limit => 450;
	public override bool SharesVehicles => true;
	public override bool Fits( MapKind map ) => map.Id is "mp_arnhem" or "mp_berlin" or "mp_bocage" or "mp_cassino" or "mp_foy" or "mp_italy" or "mp_kursk" or "mp_neuville" or "mp_ponyri" or "mp_rhinevalley" or "mp_sicily" or "mp_stalingrad" or "mp_tigertown" or "mp_uo_stanjel";

	MapThing[] _places = [];
	int _next, _held;
	Goal _radio;
	TimeUntil _appears, _wave;
	bool _isThere;

	public override void Start()
	{
		_places = Things.Where( x => x.Name == "hqradio" ).OrderBy( _ => Game.Random.Float() ).ToArray();
		(_next, _wave) = (0, WaveTime);
		Match.Tell( Team.None, Match.Text( "HQ_OBJ_TEXT", Match.Limit.ToString() ) );
		Prepare();
	}

	/// <summary>Everyone can see where the next one will be.</summary>
	void Prepare()
	{
		Clear();
		if ( _places.Length == 0 ) return;
		var place = _places[_next++ % _places.Length];
		_radio = Put( "Radio", place.At, null, place );
		_radio.SetIcon( SoonIcon );
		_radio.Reach = 0;
		(_appears, _isThere, _held) = (FirstWait, false, 0);
	}

	string IconOf( Team team ) => $"gfx/hud/hud@objective_{Match.NationOf( team )}";

	public override void Tick()
	{
		if ( _wave ) EndWave();
		if ( !_radio.IsValid() ) return;
		if ( !_isThere )
		{
			if ( !_appears ) return;
			_isThere = true;
			_radio.ModelName = Free;
			_radio.SetIcon( NoIcon );
			return;
		}
		var near = Match.People().Where( x => !x.Drives && x.At.Distance( _radio.WorldPosition ) <= Radius && MathF.Abs( x.At.z - _radio.WorldPosition.z ) <= HighReach ).Select( x => x.Team ).ToArray();
		int allies = near.Count( x => x == Team.Allies ), axis = near.Length - allies;
		if ( _radio.Owner == Team.None )
		{
			var alone = allies > 0 && axis == 0 ? Team.Allies : axis > 0 && allies == 0 ? Team.Axis : Team.None;
			if ( Work( alone, "HQ_CAPTURNING_RADIO", CaptureTime ) ) Capture( alone );
			return;
		}
		var enemy = Other( _radio.Owner );
		if ( Work( (enemy == Team.Allies ? allies : axis) > 0 ? enemy : Team.None, "HQ_DESTROYING_RADIO", DestroyTime ) ) Destroy( enemy );
	}

	bool Work( Team team, string what, float time )
	{
		if ( team == Team.None || _radio.WorkingTeam != 0 && _radio.WorkingTeam != (int)team )
		{
			_radio.StopWork();
			return false;
		}
		(_radio.WorkingTeam, _radio.Work) = ((int)team, Match.Text( what ));
		_radio.Reach = Radius;
		_radio.Progress += Time.Delta / time;
		if ( _radio.Progress < 1 ) return false;
		_radio.StopWork();
		return true;
	}

	void Capture( Team team )
	{
		(_radio.Owner, _radio.ModelName, _held) = (team, Held, 0);
		_radio.SetIcon( IconOf( team ) );
		_radio.Loop = team == Team.Allies ? "german_radio_pathfinder" : "german_radio";
		Match.Tell( Team.None, Match.Text( team == Team.Allies ? "HQ_SETUP_HQ_ALLIED" : "HQ_SETUP_HQ_AXIS" ), "explo_plant_no_tick" );
		NextWave();
	}

	void Destroy( Team by )
	{
		int points = (int)MathF.Ceiling( _wave );
		Match.PlayEffect( "fx/explosions/grenade1.efx", _radio.WorldPosition );
		Match.Tell( Team.None, Match.Text( by == Team.Axis ? "HQ_SHUTDOWN_ALLIED_HQ" : "HQ_SHUTDOWN_AXIS_HQ" ), "hq_explo_radio" );
		foreach ( var one in Match.People().Where( x => x.Team == by ).ToArray() ) Match.Award( one.Id, 3 );
		Score( by, points );
		NextWave();
		Prepare();
	}

	void Score( Team team, int points )
	{
		if ( points <= 0 ) return;
		Match.Tell( Team.None, Match.Text( $"HQ_SCORED_{NameOf( team )}", points.ToString() ), "hq_score" );
		Match.AwardTeam( team, points );
	}

	void NextWave()
	{
		_wave = WaveTime;
		Match.BringBack();
	}

	void EndWave()
	{
		NextWave();
		if ( !_radio.IsValid() || _radio.Owner is not (Team.Allies or Team.Axis) ) return;
		var team = _radio.Owner;
		foreach ( var one in Match.People().Where( x => x.Team == team ).ToArray() ) Match.Award( one.Id, 3 );
		Score( team, (int)WaveTime );
		if ( ++_held < MostHeld || !_radio.IsValid() ) return;
		Match.Tell( Team.None, Match.Text( $"HQ_MAXHOLDTIME_{NameOf( team )}" ), "hq_explo_radio" );
		Prepare();
	}

	/// <summary>Those who died right after everyone came back don't have to wait for all of it.</summary>
	public override float? BackIn( Guid id ) => _wave > WaveTime - GraceTime ? GraceTime : _wave;

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		if ( !_radio.IsValid() ) return null;
		// Stay until it's done
		if ( _isThere && _radio.Owner != team ) return _radio.WorldPosition + Vector3.Random.WithZ( 0 ) * 70;
		return Game.Random.Float() < 0.2f ? null : _radio.WorldPosition + Vector3.Random.WithZ( 0 ) * 260;
	}
}

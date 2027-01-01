namespace IWEngine.CallOfDuty;

/// <summary>Search and Destroy: one side blows up one of two places, and nobody comes back before the next round.</summary>
sealed class SearchRules : ModeRules
{
	const float PlantTime = 5, DefuseTime = 10, BombTime = 60, DefuseReach = 64, BlastRadius = 500, BlastMost = 2000, BlastLeast = 1000;
	const string Planted = "mp_bomb1_defuse";

	public override string Title => "Search and Destroy";
	public override string About => "One side has to blow up target A or B, the other stops them. Nobody comes back before the next round.";
	public override string[] Kinds => ["sd", "bombzone", "blocker"];
	public override int Limit => 10;
	public override float RoundMinutes => 4;
	public override bool Fits( MapKind map ) => map.Id is not ("mp_chateau" or "mp_ship");

	Goal _bomb;
	Goal _where;
	Guid _planter;
	Team Attackers => AttackersBy( "attackers" );

	public override Transform[] StartsOf( Guid id, Team team ) => Named( team == Team.Axis ? "mp_searchanddestroy_spawn_axis" : "mp_searchanddestroy_spawn_allied" );

	public override void Start()
	{
		_bomb = _where = null;
		foreach ( var letter in new[] { "A", "B" } )
		{
			if ( Find( $"bombzone_{letter}" ) is not { } area ) continue;
			var zone = Put( $"Target {letter}", new Transform( area.Middle ), null, area );
			zone.SetIcon( $"gfx/hud/hud@objective{letter}" );
			zone.Reach = 0;
			zone.SetHint( Attackers, "Hold [{+activate}] to plant explosives" );
		}
		Match.Tell( Attackers, Match.Text( "SD_OBJ_ATTACKERS" ) );
		Match.Tell( Other( Attackers ), Match.Text( "SD_OBJ_DEFENDERS" ) );
	}

	public override void Tick()
	{
		if ( _bomb.IsValid() )
		{
			if ( WorkOn( _bomb, WorkerAt( _bomb, Other( Attackers ), x => x.Distance( _bomb.WorldPosition ) < DefuseReach ), "Defusing explosives", DefuseTime ) is var done && done )
			{
				_bomb.Loop = null;
				var hero = Match.LastWorker;
				Match.Award( hero, 5 );
				Match.PlayAt( "MP_bomb_defuse", _bomb.WorldPosition );
				Match.EndRound( Other( Attackers ), Match.Text( "SD_EXPLOSIVESDEFUSED" ), "MP_announcer_bomb_defused" );
				return;
			}
			if ( _bomb.Worker != Guid.Empty ) Match.LastWorker = _bomb.Worker;
			// The bomb does the rest without its people
			if ( Eliminated() == Other( Attackers ) ) Match.EndRound( Attackers, Match.Text( $"SD_{NameOf( Other( Attackers ) )}HAVEBEENELIMINATED" ) );
			return;
		}
		foreach ( var zone in Goals.ToArray() )
		{
			var worker = WorkerAt( zone, Attackers, x => zone.Thing.Holds( x + Vector3.Up * 8 ) );
			if ( !WorkOn( zone, worker, "Planting explosives", PlantTime ) || worker is not { } planter ) continue;
			Plant( zone, planter );
			return;
		}
		if ( Eliminated() is var gone && gone != Team.None ) Match.EndRound( Other( gone ), Match.Text( $"SD_{NameOf( gone )}HAVEBEENELIMINATED" ) );
	}

	void Plant( Goal zone, Match.Person planter )
	{
		(_where, _planter) = (zone, planter.Id);
		var turn = Rotation.FromYaw( Game.Random.Float( 360 ) );
		_bomb = Put( "Bomb", new Transform( OnFloor( planter.At ), turn ), Planted );
		_bomb.SetIcon( "gfx/hud/hud@bombplanted" );
		_bomb.Loop = "bomb_tick";
		_bomb.Reach = DefuseReach;
		_bomb.SetHint( Other( Attackers ), "Hold [{+activate}] to defuse the explosives" );
		foreach ( var other in Goals.Where( x => x != _bomb ) )
		{
			other.SetIcon( null );
			(other.AlliesHint, other.AxisHint) = (null, null);
			other.StopWork();
		}
		Match.Award( planter.Id, 5 );
		Match.SetClock( BombTime );
		Match.PlayAt( "MP_bomb_plant", _bomb.WorldPosition );
		Match.Tell( Team.None, Match.Text( "SD_EXPLOSIVESPLANTED" ), "MP_announcer_bomb_planted" );
	}

	public override void TimeUp()
	{
		if ( !_bomb.IsValid() )
		{
			Match.EndRound( Other( Attackers ), Match.Text( "SD_TIMEHASEXPIRED" ) );
			return;
		}
		var at = _bomb.WorldPosition;
		var planter = Match.BodyOf( _planter );
		_bomb.GameObject.Destroy();
		Match.Explode( _where.Thing["script_noteworthy"] );
		Match.PlayEffect( "fx/explosions/mp_bomb.efx", at );
		Match.PlayAt( "explo_rock", at );
		Match.EndRound( Attackers, Match.Text( Attackers == Team.Axis ? "SD_AXISMISSIONACCOMPLISHED" : "SD_ALLIEDMISSIONACCOMPLISHED" ) );
		Blasts.Hurt( BlastRadius, BlastMost, BlastLeast, at + Vector3.Up * 24, null, planter, null, float.MaxValue, true );
	}

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		if ( _bomb.IsValid() ) return team == Attackers && at.Distance( _bomb.WorldPosition ) < 500 ? _bomb.WorldPosition + Vector3.Random.WithZ( 0 ) * 350 : _bomb.WorldPosition + Vector3.Random.WithZ( 0 ) * 20;
		var zones = Goals.Where( x => x.IsValid() && x.Thing is not null ).ToArray();
		if ( zones.Length == 0 ) return null;
		// They change their minds with every round
		var zone = zones[(LuckOf( id, 97 ) + Match.Round) % zones.Length];
		if ( team == Attackers ) return Within( zone.Thing );
		return at.Distance( zone.WorldPosition ) > 700 || Game.Random.Float() < 0.5f ? Within( zone.Thing ) + Vector3.Random.WithZ( 0 ) * 300 : null;
	}
}

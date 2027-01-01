namespace IWEngine.CallOfDuty;

/// <summary>Behind Enemy Lines: a few Allies are hunted by everyone else. Whoever kills one takes their place.</summary>
sealed class BehindLinesRules : ModeRules
{
	const float PointTime = 10, ShowTime = 6;

	public override string Title => "Behind Enemy Lines";
	public override string About => "A few Allies hide from everyone else and get points for staying alive. Kill one to take their place.";
	public override string[] Kinds => ["bel"];
	public override int Limit => 50;
	public override bool ScoresTeams => false;
	public override bool SharesVehicles => true;

	readonly Dictionary<Guid, TimeSince> _alive = [];
	readonly Dictionary<Guid, Goal> _marks = [];
	TimeUntil _shows;

	static int AlliesFor( int everyone ) => 1 + Math.Max( 0, everyone * 3 / 4 - 1 ) / 3;

	public override Transform[] StartsOf( Guid id, Team team ) => Map?.Starts.GetValueOrDefault( "mp_deathmatch_spawn" ) ?? [];

	public override void Start()
	{
		_alive.Clear();
		_marks.Clear();
		_shows = 0;
	}

	public override void Tick()
	{
		// Everyone starts on the big side
		int wanted = AlliesFor( Match.CountOf( Team.Allies ) + Match.CountOf( Team.Axis ) );
		if ( Match.CountOf( Team.Allies ) < wanted && Match.Members( Team.Axis ).ToArray() is { Length: > 1 } others ) Swap( Game.Random.FromArray( others ), Team.Allies );
		else if ( Match.CountOf( Team.Allies ) > wanted ) Swap( Match.Members( Team.Allies ).Last(), Team.Axis );

		var living = Match.People().Where( x => x.Team == Team.Allies ).ToArray();
		foreach ( var id in _alive.Keys.Where( x => living.All( y => y.Id != x ) ).ToArray() ) _alive.Remove( id );
		foreach ( var id in _marks.Keys.Where( x => living.All( y => y.Id != x ) ).ToArray() )
			if ( _marks.Remove( id, out var gone ) && gone.IsValid() ) gone.GameObject.Destroy();
		foreach ( var one in living )
		{
			if ( !_alive.TryGetValue( one.Id, out var since ) ) _alive[one.Id] = 0;
			else if ( since > PointTime )
			{
				_alive[one.Id] = 0;
				Match.Award( one.Id, 1 );
			}
		}
		if ( !_shows ) return;
		_shows = ShowTime;
		foreach ( var one in living )
		{
			if ( !_marks.TryGetValue( one.Id, out var mark ) || !mark.IsValid() )
			{
				_marks[one.Id] = mark = Put( "Allied soldier", new Transform( one.At ), null );
				mark.AxisIcon = "gfx/hud/hud@objective_bel";
				mark.Reach = 0;
			}
			mark.WorldPosition = one.At;
		}
	}

	void Swap( Guid id, Team team )
	{
		Match.ChangeSide( id, team );
		Match.Tell( Team.None, Match.Text( team == Team.Allies ? "BEL_IS_NOW_ALLIED" : "BEL_MOVED_TO_AXIS", Match.NameOf( id ) ) );
		Match.TellOne( id, Match.Text( team == Team.Allies ? "BEL_OBJ_ALLIED" : "BEL_OBJ_AXIS" ) );
	}

	public override void Died( Guid victim, Guid killer, Vector3 at )
	{
		if ( Match.TeamOf( victim ) != Team.Allies ) return;
		Match.ChangeSide( victim, Team.Axis );
		if ( killer == Guid.Empty || killer == victim || Match.TeamOf( killer ) != Team.Axis ) return;
		Match.Tell( Team.None, Match.Text( "BEL_KILLED_ALLIED_SOLDIER", Match.NameOf( killer ) ) );
		Swap( killer, Team.Allies );
	}

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		var marks = _marks.Values.Where( x => x.IsValid() ).ToArray();
		if ( team == Team.Axis ) return marks.Length > 0 && Game.Random.Float() < 0.7f ? marks.MinBy( x => x.WorldPosition.Distance( at ) ).WorldPosition + Vector3.Random.WithZ( 0 ) * 300 : null;
		// Away from where the others are
		var starts = StartsOf( id, team );
		var enemies = Match.People().Where( x => x.Team == Team.Axis ).Select( x => x.At ).ToArray();
		return starts.Length == 0 || enemies.Length == 0 ? null : starts.OrderBy( _ => Game.Random.Float() ).Take( 6 ).MaxBy( x => enemies.Min( y => y.Distance( x.Position ) ) ).Position;
	}
}

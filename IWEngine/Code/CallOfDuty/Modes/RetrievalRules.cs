namespace IWEngine.CallOfDuty;

/// <summary>Retrieval: one side carries papers or a radio away, and nobody comes back before the next round.</summary>
sealed class RetrievalRules : ModeRules
{
	const float TakeTime = 0.6f, TakeReach = 72;
	const string Star = "gfx/hud/objective", GoalIcon = "gfx/hud/hud@objective_bel";

	public override string Title => "Retrieval";
	public override string About => "One side has to find the objective and bring it to the goal, the other stops them. Nobody comes back before the next round.";
	public override string[] Kinds => ["re", "retrieval"];
	public override int Limit => 10;
	public override float RoundMinutes => 4;
	public override bool Fits( MapKind map ) => map.Id is not "mp_ponyri";

	Team Attackers => AttackersBy( "re_attackers" );
	MapThing _home;
	int _left;

	public override Transform[] StartsOf( Guid id, Team team ) => Named( team == Team.Axis ? "mp_retrieval_spawn_axis" : "mp_retrieval_spawn_allied" );

	public override void Start()
	{
		_left = 0;
		foreach ( var thing in Things.Where( x => x.Name == "retrieval_objective" ).ToArray() )
		{
			var group = Things.Where( x => x.Name == thing.Target ).ToArray();
			_home ??= group.FirstOrDefault( x => x.Class == "trigger_multiple" );
			// It's somewhere else in every round
			var place = Game.Random.FromArray( group.Where( x => x.Class == "mp_retrieval_objective" ).Select( x => x.At ).Append( thing.At ).ToArray() );
			var item = Put( thing["script_objective_name"] ?? "Objective", place, thing.Model, thing );
			item.SetIcon( Star );
			item.Reach = TakeReach;
			item.SetHint( Attackers, Match.Text( "RE_PRESS_TO_PICKUP", item.GameObject.Name ) );
			item.SetHint( Other( Attackers ), Match.Text( $"RE_PICKUP_{NameOf( Attackers )}_ONLY", item.GameObject.Name ) );
			_left++;
		}
		if ( _home is not null )
		{
			var goal = Put( "Goal", new Transform( _home.Middle ), null, _home );
			goal.SetIcon( GoalIcon );
			goal.Reach = 0;
		}
		Match.Tell( Attackers, Match.Text( "RE_ATTACKERS_OBJ_TEXT_GENERIC" ) );
		Match.Tell( Other( Attackers ), Match.Text( "RE_DEFENDERS_OBJ_TEXT_GENERIC" ) );
	}

	IEnumerable<Goal> Items => Goals.Where( x => x.IsValid() && x.Thing != _home );

	public override void Tick()
	{
		foreach ( var item in Items.ToArray() )
		{
			if ( item.Carrier == Guid.Empty )
			{
				var worker = WorkerAt( item, Attackers, x => (x + Vector3.Up * 30).Distance( item.WorldPosition ) < TakeReach );
				if ( !WorkOn( item, worker, null, TakeTime ) || worker is not { } taker || Carries( taker.Id ) ) continue;
				item.Carrier = taker.Id;
				Match.PlayAt( "re_pickup_paper", taker.At );
				Match.Tell( Team.None, Match.Text( "RE_OBJ_PICKED_UP_NOSTARS", item.GameObject.Name ) );
				continue;
			}
			if ( Match.BodyOf( item.Carrier ) is not { } body )
			{
				Drop( item, item.WorldPosition );
				continue;
			}
			item.WorldPosition = body.WorldPosition;
			if ( _home?.Holds( body.WorldPosition, 16 ) != true ) continue;
			Match.Award( item.Carrier, 5 );
			Match.Tell( Team.None, Match.Text( "RE_OBJ_CAPTURED", item.GameObject.Name ), "re_pickup_paper" );
			item.GameObject.Destroy();
			Goals.Remove( item );
			if ( --_left > 0 ) continue;
			Match.EndRound( Attackers, Match.Text( "RE_OBJ_CAPTURED_ALL" ) );
			return;
		}
		if ( Eliminated() is var gone && gone != Team.None ) Match.EndRound( Other( gone ), Match.Text( $"RE_ELIMINATED_{NameOf( gone )}" ) );
	}

	void Drop( Goal item, Vector3 at )
	{
		item.Carrier = Guid.Empty;
		bool lost = DeadlyArea.IsIn( Scene, at );
		item.WorldTransform = lost ? item.Home : new Transform( OnFloor( at ) + Vector3.Up * 2, item.WorldRotation );
		Match.Tell( Team.None, Match.Text( lost ? "RE_OBJ_INMINES" : "RE_OBJ_DROPPED", item.GameObject.Name ) );
	}

	public override void Died( Guid victim, Guid killer, Vector3 at )
	{
		foreach ( var item in Items.Where( x => x.Carrier == victim ).ToArray() ) Drop( item, at );
	}

	public override void TimeUp() => Match.EndRound( Other( Attackers ), Match.Text( "RE_TIMEEXPIRED" ) );

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		if ( Carries( id ) && _home is not null ) return Within( _home );
		var items = Items.ToArray();
		if ( items.Length == 0 ) return null;
		var item = items[(LuckOf( id, 97 ) + Match.Round) % items.Length];
		if ( team == Attackers && item.Carrier == Guid.Empty && !CanReach( at, item.WorldPosition ) ) item = items.FirstOrDefault( x => x.Carrier == Guid.Empty && CanReach( at, x.WorldPosition ) ) ?? item;
		if ( team == Attackers ) return item.Carrier == Guid.Empty ? OnFloor( item.WorldPosition + Vector3.Up * 20 ) : item.WorldPosition + Vector3.Random.WithZ( 0 ) * 200;
		// Half of them wait at the goal
		if ( _home is not null && LuckOf( id, 2 ) == 0 && Game.Random.Float() < 0.6f ) return Within( _home ) + Vector3.Random.WithZ( 0 ) * 250;
		return item.Home.Position + Vector3.Random.WithZ( 0 ) * 350;
	}
}

namespace IWEngine.CallOfDuty;

/// <summary>Base Assault, from United Offensive: break open the enemy's bunkers with heavy weapons, then blow them up from inside.</summary>
sealed class BaseRules : ModeRules
{
	const float MostHealth = 24500, PlantTime = 15, DefuseTime = 10, BombTime = 60, BombReach = 150, WaveTime = 10, WarnTime = 10, StageShare = 0.5f;

	public override string Title => "Base Assault";
	public override string About => "Break open the enemy's bases with tanks and rockets, plant the bomb inside and guard it until it goes off.";
	public override string[] Kinds => ["bas"];
	public override int Limit => 3;
	public override bool Fits( MapKind map ) => map.Id is "mp_foy" or "mp_italy" or "mp_kursk" or "mp_ponyri" or "mp_rhinevalley";

	enum Stage { Whole, Open, Armed, Gone }

	sealed class Base
	{
		public Goal Goal;
		public Team Team;
		public string Group;
		public Vector3 Bomb;
		public Stage Stage;
		public float Health = MostHealth;
		public TimeUntil Bang;
		public Goal Planted;
		public Guid Planter;
		public TimeUntil NextWarning;
		public string Look;
	}

	readonly List<Base> _bases = [];
	TimeUntil _wave;

	public override Transform[] StartsOf( Guid id, Team team )
	{
		var standing = _bases.Where( x => x.Team == team && x.Stage != Stage.Gone ).Select( x => x.Group ).ToHashSet();
		var name = team == Team.Axis ? "mp_gmi_bas_axis" : "mp_gmi_bas_allies";
		var own = Things.Where( x => x.Class?.StartsWith( name ) == true ).ToArray();
		return (own.Where( x => x.Name is null || standing.Contains( x.Name ) ).ToArray() is { Length: > 0 } near ? near : own).Select( x => x.At ).ToArray();
	}

	public override float? BackIn( Guid id ) => MathF.Max( 1, _wave );

	public override void Start()
	{
		_wave = WaveTime;
		_bases.Clear();
		foreach ( var thing in Things.Where( x => x.Name == "gmi_base" ).ToArray() )
		{
			var team = thing["script_team"] == "axis" ? Team.Axis : Team.Allies;
			var look = thing.BaseModel;
			var goal = Put( team == Team.Axis ? "Axis Base" : "Allied Base", thing.At, look, thing );
			(goal.Owner, goal.IsSolid, goal.Condition, goal.Reach) = (team, true, 1, 0);
			var spot = Things.FirstOrDefault( x => x.Name == thing.Target && x.Class == "trigger_lookat" );
			var one = new Base { Goal = goal, Team = team, Group = thing.Target, Look = look, Bomb = (spot is null ? null : Find( spot.Target ))?.At.Position ?? spot?.Middle ?? thing.At.Position };
			goal.Hurt = x => Hit( one, x );
			_bases.Add( one );
			Icon( one );
		}
		Match.Tell( Team.None, Match.Text( "GMI_BAS_ATTACKER_OBJECTIVE" ) );
	}

	void Icon( Base one )
	{
		one.Goal.RowIcon = one.Stage switch
		{
			Stage.Gone => "gfx/hud/baseassault/hud@ba_death",
			Stage.Armed => "gfx/hud/baseassault/hud@ba_bomb",
			_ => Letter( one.Team ) switch { "b" => "gfx/hud/hud@b_flag_nobase2", "r" => "gfx/hud/hud@r_flag_nobase", "g" => "gfx/hud/hud@g_flag_nobase3", _ => "gfx/hud/hud@a_flag_nobase" }
		};
		one.Goal.SetIcon( one.Stage switch { Stage.Gone => null, Stage.Armed => "gfx/hud/hud@bombplanted", _ => $"gfx/hud/hud@objective_{Match.NationOf( one.Team )}" } );
		one.Goal.Condition = one.Stage == Stage.Gone ? -1 : one.Health / MostHealth;
	}

	void Hit( Base one, DamageInfo damage )
	{
		if ( one.Stage != Stage.Whole || !Match.IsPlaying || !damage.Tags.Contains( "explosion" ) ) return;
		var attacker = Match.FighterOf( damage.Attacker );
		if ( attacker == Guid.Empty || Match.TeamOf( attacker ) == one.Team || damage.Weapon?.GetComponentInParent<Vehicle>()?.Kind?.IsFixed == true ) return;
		one.Health = MathF.Max( 0, one.Health - damage.Damage );
		if ( one.NextWarning )
		{
			one.NextWarning = WarnTime;
			Match.Speak( one.Team, "gen_underattack" );
		}
		if ( one.Health > 0 )
		{
			if ( one.Health < MostHealth * StageShare ) one.Goal.ModelName = $"{one.Look}_predmg";
			Icon( one );
			return;
		}
		one.Stage = Stage.Open;
		one.Goal.ModelName = $"{one.Look}_dmg";
		one.Goal.SetHint( Other( one.Team ), null );
		Match.Explode( $"{one.Group}:open" );
		Match.PlayEffect( "fx/map_mp/mp_bas_bunkerexp.efx", one.Goal.WorldPosition + Vector3.Up * 100 );
		Match.PlayAt( "explo_rock", one.Goal.WorldPosition );
		foreach ( var id in Match.Members( Other( one.Team ) ).ToArray() ) Match.Award( id, 4 );
		Match.Speak( one.Team, "gen_breached" );
		var hint = Put( "Bomb", new Transform( one.Bomb ), null );
		hint.Reach = BombReach;
		one.Planted = hint;
		Offer( one );
		Icon( one );
	}

	/// <summary>Tell both sides what they can do there.</summary>
	void Offer( Base one )
	{
		var (enemy, armed) = (Other( one.Team ), one.Stage == Stage.Armed);
		one.Planted.SetHint( enemy, armed ? null : Match.Text( "GMI_BAS_USE_TO_PLANT" ) );
		one.Planted.SetHint( one.Team, armed ? Match.Text( "GMI_BAS_USE_TO_DEFUSE" ) : null );
	}

	public override void Tick()
	{
		if ( _wave )
		{
			_wave = WaveTime;
			Match.BringBack();
		}
		foreach ( var one in _bases.ToArray() )
		{
			if ( one.Stage is not (Stage.Open or Stage.Armed) || !one.Planted.IsValid() ) continue;
			bool armed = one.Stage == Stage.Armed;
			var team = armed ? one.Team : Other( one.Team );
			var worker = WorkerAt( one.Planted, team, x => (x + Vector3.Up * 20).Distance( one.Bomb ) < BombReach )
				?? Match.People().Where( x => x.Team == team && x.Soldier.IsValid() && !x.Drives && Match.IsHolding( x ) && IsAbove( x.At, one.Bomb ) ).OrderBy( x => x.Id == one.Planted.Worker ? 0 : 1 ).Select( x => (Match.Person?)x ).FirstOrDefault();
			if ( WorkOn( one.Planted, worker, Match.Text( armed ? "GMI_BAS_DIFFUSING_BOMB" : "GMI_BAS_PLANTING_BOMB" ), armed ? DefuseTime : PlantTime ) && worker is { } hero )
			{
				Match.Award( hero.Id, armed ? 4 : 2 );
				one.Stage = armed ? Stage.Open : Stage.Armed;
				one.Planted.ModelName = armed ? null : "mp_bomb1_defuse";
				one.Planted.Loop = armed ? null : "bomb_tick";
				one.Bang = BombTime;
				one.Planter = hero.Id;
				Match.PlayAt( armed ? "MP_bomb_defuse" : "MP_bomb_plant", one.Bomb );
				Match.Speak( Team.None, armed ? "bomb_diffused" : "bomb_planted" );
				Offer( one );
				Icon( one );
			}
			else if ( armed && one.Bang )
			{
				Destroy( one );
				if ( !Match.IsPlaying ) return;
			}
		}
	}

	/// <summary>It's in the cellar, and soldiers can't climb down ladders. The floor above it will do for them.</summary>
	static bool IsAbove( Vector3 at, Vector3 bomb ) => at.WithZ( 0 ).Distance( bomb.WithZ( 0 ) ) < BombReach * 1.8f && at.z - bomb.z is > -20 and < 280;

	void Destroy( Base one )
	{
		one.Stage = Stage.Gone;
		// Between what's left of the walls
		var rubble = Put( "Rubble", one.Goal.WorldTransform, $"{one.Look}_rubble" );
		(rubble.IsSolid, rubble.Reach) = (true, 0);
		one.Planted.GameObject.Destroy();
		Match.Explode( one.Group );
		Match.PlayEffect( "fx/map_mp/mp_bas_bombexp.efx", one.Goal.WorldPosition + Vector3.Up * 100 );
		Match.PlayAt( "explo_rock", one.Goal.WorldPosition );
		Blasts.Hurt( 400, 1500, 200, one.Bomb + Vector3.Up * 20, null, Match.BodyOf( one.Planter ), null, float.MaxValue, true );
		foreach ( var id in Match.Members( Other( one.Team ) ).ToArray() ) Match.Award( id, 5 );
		Match.Speak( one.Team, "gen_destroyed" );
		Icon( one );
		Match.AwardTeam( Other( one.Team ), 1 );
		if ( !Match.IsPlaying || _bases.Any( x => x.Team == one.Team && x.Stage != Stage.Gone ) ) return;
		Match.Finish();
	}

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		if ( _bases.FirstOrDefault( x => x.Team == team && x.Stage == Stage.Armed ) is { } danger && LuckOf( id, 2 ) == 0 ) return danger.Bomb;
		if ( _bases.Where( x => x.Team != team && x.Stage is Stage.Open or Stage.Armed && x.Team != team ).MinBy( x => x.Bomb.Distance( at ) ) is { } open ) return open.Bomb + Vector3.Random.WithZ( 0 ) * (open.Stage == Stage.Armed ? 200 : 30);
		var target = _bases.Where( x => x.Team != team && x.Stage == Stage.Whole ).MinBy( x => x.Goal.WorldPosition.Distance( at ) );
		return target is null || LuckOf( id, 4 ) == 0 ? null : target.Goal.WorldPosition + Vector3.Random.WithZ( 0 ) * 900;
	}

	public override Vector3? TargetFor( Team team, Vector3 at ) => _bases.Where( x => x.Team != team && x.Stage == Stage.Whole && x.Goal.WorldPosition.Distance( at ) < 3500 ).MinBy( x => x.Goal.WorldPosition.Distance( at ) ) is { } target ? target.Goal.WorldPosition + Vector3.Up * 110 : null;
}

namespace IWEngine.CallOfDuty;

/// <summary>Capture the Flag, from United Offensive.</summary>
sealed class FlagRules : ModeRules
{
	const float TouchReach = 48, TouchHigh = 90, ReturnTime = 20, WaitTime = 5, GuardReach = 700;

	public override string Title => "Capture the Flag";
	public override string About => "Take the enemy's flag to your own. Yours has to be at home for it to count.";
	public override string[] Kinds => ["ctf"];
	public override int Limit => 5;
	public override bool Fits( MapKind map ) => map.IsNewer;
	public override float? BackIn( Guid id ) => WaitTime;

	readonly Dictionary<Team, MapThing> _goals = [];
	Goal FlagOf( Team team ) => Goals.FirstOrDefault( x => x.IsValid() && x.Owner == team );

	public override Transform[] StartsOf( Guid id, Team team )
	{
		var name = team == Team.Axis ? "mp_uo_spawn_axis" : "mp_uo_spawn_allies";
		return [.. Named( name ), .. Map?.StartsFor( $"{name}_secondary", Kinds ) ?? []];
	}

	public override void Start()
	{
		_goals.Clear();
		foreach ( var team in new[] { Team.Allies, Team.Axis } )
		{
			if ( Find( $"ctf_flag_{NameOf( team ).ToLowerInvariant()}" ) is not { } thing ) continue;
			var flag = Put( team == Team.Axis ? "Axis Flag" : "Allies Flag", thing.At, thing.Model, thing );
			(flag.Owner, flag.Reach) = (team, 0);
			flag.SetIcon( $"gfx/hud/hud@objective_{Match.NationOf( team )}" );
			// The place where those of the other side have to go is named by what they take
			var spot = Things.FirstOrDefault( x => x.Class == "mp_gmi_ctf_flag" && x.At.Position.WithZ( 0 ).Distance( thing.At.Position.WithZ( 0 ) ) > 400 );
			if ( spot is not null && Find( spot.Target ) is { } far ) _goals[far.Middle.Distance( thing.At.Position ) < 400 ? team : Other( team )] = far;
		}
		Match.Tell( Team.None, Match.Text( "GMI_CTF_ATTACKER_OBJECTIVE" ) );
	}

	static bool Touches( Vector3 person, Vector3 flag ) => person.WithZ( 0 ).Distance( flag.WithZ( 0 ) ) < TouchReach && MathF.Abs( person.z - flag.z ) < TouchHigh;

	public override void Tick()
	{
		var people = Match.People().Where( x => !x.Drives ).ToArray();
		foreach ( var flag in Goals.ToArray() )
		{
			var (own, enemy) = (flag.Owner, Other( flag.Owner ));
			if ( flag.Carrier != Guid.Empty )
			{
				if ( Match.BodyOf( flag.Carrier ) is not { } body )
				{
					Drop( flag, flag.WorldPosition );
					continue;
				}
				flag.WorldPosition = body.WorldPosition;
				if ( FlagOf( enemy ) is { IsHome: true } home && (Touches( body.WorldPosition, home.Home.Position ) || _goals.GetValueOrDefault( enemy )?.Holds( body.WorldPosition + Vector3.Up * 8 ) == true) ) Capture( flag, enemy );
				continue;
			}
			if ( !flag.IsHome && flag.SinceDropped > ReturnTime )
			{
				Return( flag );
				Match.Tell( Team.None, Match.Text( $"GMI_CTF_{NameOf( own )}_FLAG_TIMEOUT_RETURNING" ), "~flag_returned", own );
				continue;
			}
			var near = people.Where( x => Touches( x.At, flag.WorldPosition ) ).ToArray();
			if ( near.Length == 0 ) continue;
			if ( near.FirstOrDefault( x => x.Team == enemy ) is { Body: not null } thief ) Take( flag, thief.Id );
			else if ( !flag.IsHome )
			{
				Match.Award( near[0].Id, 3 );
				Return( flag );
				Match.Tell( Team.None, Match.Text( $"GMI_CTF_PLAYER_RETURNED_FLAG_{NameOf( own )}", Match.NameOf( near[0].Id ) ), "~flag_returned", own );
			}
		}
	}

	void Take( Goal flag, Guid id )
	{
		var (own, enemy) = (flag.Owner, Other( flag.Owner ));
		flag.Carrier = id;
		flag.ModelName = $"o_ctf_flag_{Letter( own )}";
		// Only friends know where it is now
		flag.SetIcon( null );
		if ( enemy == Team.Allies ) flag.AlliesIcon = $"gfx/hud/hud@objective_{Match.NationOf( own )}";
		else flag.AxisIcon = $"gfx/hud/hud@objective_{Match.NationOf( own )}";
		Match.Tell( Team.None, Match.Text( $"GMI_CTF_{NameOf( own )}_FLAG_TAKEN", Match.NameOf( id ) ) );
		Match.Speak( enemy, "grabbed_enemy_flag" );
		Match.Speak( own, "our_flag_taken" );
		Match.TellOne( id, Match.Text( $"GMI_CTF_{NameOf( enemy )}_PICKED_UP_FLAG" ) );
	}

	void Return( Goal flag )
	{
		(flag.Carrier, flag.ModelName, flag.WorldTransform) = (Guid.Empty, flag.Thing.Model, flag.Home.WithScale( 1 ));
		flag.SetIcon( $"gfx/hud/hud@objective_{Match.NationOf( flag.Owner )}" );
	}

	void Drop( Goal flag, Vector3 at )
	{
		flag.Carrier = Guid.Empty;
		if ( DeadlyArea.IsIn( Scene, at ) )
		{
			Return( flag );
			Match.Tell( Team.None, Match.Text( $"GMI_CTF_{NameOf( flag.Owner )}_FLAG_RETURNED" ), "~flag_returned", flag.Owner );
			return;
		}
		flag.WorldTransform = new Transform( OnFloor( at ) );
		flag.SinceDropped = 0;
		flag.ModelName = Find( $"ctf_flag_{NameOf( flag.Owner ).ToLowerInvariant()}_mobile" )?.Model ?? flag.Thing.Model;
		flag.SetIcon( $"gfx/hud/hud@objective_{Match.NationOf( flag.Owner )}" );
		Match.Tell( Team.None, Match.Text( $"GMI_CTF_{NameOf( flag.Owner )}_FLAG_DROPPED" ) );
	}

	void Capture( Goal flag, Team by )
	{
		var hero = flag.Carrier;
		Return( flag );
		Match.Tell( Team.None, Match.Text( $"GMI_CTF_PLAYER_CAPTURED_FLAG_{NameOf( by )}", Match.NameOf( hero ) ) );
		Match.Speak( by, "captured_flag" );
		Match.Speak( Other( by ), "our_flag_captured" );
		foreach ( var id in Match.Members( by ).ToArray() ) Match.Award( id, id == hero ? 8 : 5 );
		Match.AwardTeam( by, 1 );
	}

	public override void Died( Guid victim, Guid killer, Vector3 at )
	{
		bool carried = false;
		foreach ( var flag in Goals.Where( x => x.IsValid() && x.Carrier == victim ).ToArray() )
		{
			Drop( flag, at );
			carried = true;
		}
		if ( killer == Guid.Empty || killer == victim || Match.TeamOf( killer ) is var team && team == Match.TeamOf( victim ) ) return;
		if ( !carried && FlagOf( Match.TeamOf( killer ) ) is not { } own || !carried && FlagOf( Match.TeamOf( killer ) ).WorldPosition.Distance( at ) > GuardReach ) return;
		Match.Award( killer, 3 );
		Match.Tell( Team.None, Match.Text( $"GMI_CTF_DEFENDED_{NameOf( Match.TeamOf( killer ) )}_FLAG", Match.NameOf( killer ) ) );
	}

	public override Vector3? PlaceFor( Guid id, Team team, Vector3 at )
	{
		if ( FlagOf( team ) is not { } own || FlagOf( Other( team ) ) is not { } theirs ) return null;
		if ( theirs.Carrier == id ) return own.Home.Position;
		// Whoever has it has to be stopped, and whatever lies around brought back
		if ( !own.IsHome && LuckOf( id, 2 ) == 0 ) return own.WorldPosition;
		if ( LuckOf( id, 4 ) == 1 ) return own.Home.Position + Vector3.Random.WithZ( 0 ) * 450;
		if ( theirs.Carrier != Guid.Empty ) return theirs.WorldPosition + Vector3.Random.WithZ( 0 ) * 150;
		return Game.Random.Float() < 0.85f ? theirs.WorldPosition : null;
	}
}

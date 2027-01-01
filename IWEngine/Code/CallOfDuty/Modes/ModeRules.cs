namespace IWEngine.CallOfDuty;

/// <summary>What a kind of match is about. Everyone has it for what it's called, only the host's one decides anything.</summary>
abstract class ModeRules
{
	/// <summary>Every kind, in the order of the lobby.</summary>
	public static MatchMode[] All => Enum.GetValues<MatchMode>();

	public static ModeRules For( MatchMode mode ) => mode switch
	{
		MatchMode.Deathmatch => new DeathmatchRules(),
		MatchMode.SearchAndDestroy => new SearchRules(),
		MatchMode.Retrieval => new RetrievalRules(),
		MatchMode.Headquarters => new HeadquartersRules(),
		MatchMode.BehindEnemyLines => new BehindLinesRules(),
		MatchMode.CaptureTheFlag => new FlagRules(),
		MatchMode.Domination => new DominationRules(),
		MatchMode.BaseAssault => new BaseRules(),
		_ => new TeamDeathmatchRules()
	};

	public abstract string Title { get; }
	public abstract string About { get; }
	/// <summary>What maps call this kind of match.</summary>
	public abstract string[] Kinds { get; }
	public abstract int Limit { get; }
	public virtual int Minutes => 30;
	public virtual bool IsTeams => true;
	/// <summary>Whether it's the sides that win, and not someone alone.</summary>
	public virtual bool ScoresTeams => IsTeams;
	/// <summary>Whether every kill is a point for the side.</summary>
	public virtual bool CountsKills => false;
	/// <summary>Minutes that a round takes, or 0 when it all goes on without rounds.</summary>
	public virtual float RoundMinutes => 0;
	/// <summary>Whether everyone can drive whatever they find, whoever it belongs to.</summary>
	public virtual bool SharesVehicles => false;
	/// <summary>Whether a map has what's needed.</summary>
	public virtual bool Fits( MapKind map ) => true;

	/// <summary>The match that it's for, on the host.</summary>
	public Match Match { get; set; }
	protected MapFiller Map => Match.Map;
	protected Scene Scene => Match.Scene;
	protected readonly List<Goal> Goals = [];

	/// <summary>Put everything where it belongs, for a match or for one more round.</summary>
	public virtual void Start() { }
	public virtual void Tick() { }
	/// <summary>The time of a round is over.</summary>
	public virtual void TimeUp() { }
	public virtual void Died( Guid victim, Guid killer, Vector3 at ) { }
	/// <summary>Seconds until someone who's dead may come back, or below zero for not before the next round. Null leaves it to Sandbox.</summary>
	public virtual float? BackIn( Guid id ) => RoundMinutes > 0 ? -1 : null;
	public virtual Transform[] StartsOf( Guid id, Team team ) => Named( "mp_teamdeathmatch_spawn" );
	/// <summary>Where a soldier goes who isn't a player, or null to go looking for enemies.</summary>
	public virtual Vector3? PlaceFor( Guid id, Team team, Vector3 at ) => null;
	/// <summary>Whether someone has their hands full.</summary>
	public bool Carries( Guid id ) => Goals.Any( x => x.IsValid() && x.Carrier == id );
	/// <summary>Something that isn't a person and that a soldier should shoot at.</summary>
	public virtual Vector3? TargetFor( Team team, Vector3 at ) => null;

	public void Clear()
	{
		foreach ( var goal in Goals ) if ( goal.IsValid() ) goal.GameObject.Destroy();
		Goals.Clear();
	}

	// What most of them need

	protected Transform[] Named( string name ) => Map?.StartsFor( name, Kinds ) is { Length: > 0 } own ? own : Map?.Starts.GetValueOrDefault( "mp_teamdeathmatch_spawn" ) ?? Map?.Starts.GetValueOrDefault( "mp_deathmatch_spawn" ) ?? [];

	protected IEnumerable<MapThing> Things => Map?.Things.Where( x => x.Belongs( Kinds ) ) ?? [];
	protected MapThing Find( string name ) => Things.FirstOrDefault( x => x.Name == name );

	protected Goal Put( string name, Transform at, string model, MapThing thing = null )
	{
		var goal = Goal.Put( Scene, name, at, model, thing );
		Goals.Add( goal );
		return goal;
	}

	protected static Team Other( Team team ) => team == Team.Axis ? Team.Allies : Team.Axis;
	protected static string NameOf( Team team ) => team == Team.Axis ? "AXIS" : "ALLIES";
	protected string Letter( Team team ) => Match.NationOf( team ) switch { "british" => "b", "russian" => "r", "german" => "g", _ => "us" };

	/// <summary>The side from the map's own script that attacks first.</summary>
	protected Team AttackersBy( string setting ) => Map?.Facts?.Script.Settings.GetValueOrDefault( setting ) == "axis" ? Team.Axis : Team.Allies;

	protected Vector3 OnFloor( Vector3 at ) => Match.OnFloor( new Transform( at ) ).Position;

	/// <summary>Somewhere in an area, on its ground.</summary>
	protected Vector3 Within( MapThing area )
	{
		var box = area.Around;
		var spot = box.Center + new Vector3( box.Size.x * Game.Random.Float( -0.3f, 0.3f ), box.Size.y * Game.Random.Float( -0.3f, 0.3f ), 0 );
		return OnFloor( spot );
	}

	/// <summary>The same for everyone all the time, so that half of them can do something else.</summary>
	protected static int LuckOf( Guid id, int most ) => (id.GetHashCode() & 0xffff) % most;

	/// <summary>Someone who holds the use key close to a place and stays there, preferably the one from before.</summary>
	protected Match.Person? WorkerAt( Goal goal, Team team, Func<Vector3, bool> isThere ) => Match.People().Where( x => x.Team == team && !x.Drives && isThere( x.At ) && Match.IsHolding( x ) ).OrderBy( x => x.Id == goal.Worker ? 0 : 1 ).Select( x => (Match.Person?)x ).FirstOrDefault();

	/// <summary>Whether soldiers get there on foot, as they can't climb ladders.</summary>
	protected bool CanReach( Vector3 from, Vector3 to )
	{
		var path = Scene.NavMesh.CalculatePath( new() { Start = from, Target = to } );
		return path.IsValid && path.Points.Count > 0 && path.Points[^1].Position is var end && end.WithZ( 0 ).Distance( to.WithZ( 0 ) ) < 80 && MathF.Abs( end.z - to.z ) < 80;
	}

	/// <returns>Whether they're done.</returns>
	protected static bool WorkOn( Goal goal, Match.Person? worker, string what, float time )
	{
		if ( worker is not { } one )
		{
			goal.StopWork();
			return false;
		}
		if ( goal.Worker != one.Id ) goal.Progress = 0;
		(goal.Worker, goal.Work) = (one.Id, what);
		goal.Progress += Time.Delta / time;
		if ( goal.Progress < 1 ) return false;
		goal.StopWork();
		return true;
	}

	/// <summary>Both sides are there at first, and then one of them is all dead.</summary>
	protected Team Eliminated()
	{
		if ( Match.SinceRound < 6 ) return Team.None;
		var living = Match.People().Select( x => x.Team ).ToHashSet();
		foreach ( var team in new[] { Team.Allies, Team.Axis } ) if ( !living.Contains( team ) && Match.CountOf( team ) > 0 ) return team;
		return Team.None;
	}
}

sealed class TeamDeathmatchRules : ModeRules
{
	public override string Title => "Team Deathmatch";
	public override string About => "Allies against Axis. Every enemy killed is a point for your team.";
	public override string[] Kinds => ["tdm"];
	public override int Limit => 100;
	public override bool CountsKills => true;
	public override bool SharesVehicles => true;
}

sealed class DeathmatchRules : ModeRules
{
	public override string Title => "Deathmatch";
	public override string About => "Everyone is on their own. Every kill is a point.";
	public override string[] Kinds => ["dm"];
	public override int Limit => 50;
	public override bool IsTeams => false;
	public override bool SharesVehicles => true;
	public override Transform[] StartsOf( Guid id, Team team ) => Map?.Starts.GetValueOrDefault( "mp_deathmatch_spawn" ) ?? [];
}

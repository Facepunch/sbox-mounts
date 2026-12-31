namespace IWEngine.WorldAtWar;

// Getting to its victim the way the game's own zombies do, on the host
public sealed partial class WarZombie
{
	/// <summary>Jumps, climbs and drops.</summary>
	[Property] public List<ZombieClip> Crossings { get; set; } = [];

	/// <summary>Anyone who is this close and in plain view is run at directly.</summary>
	const float DirectReach = 450, DirectLevel = 60;
	const float AimTime = 0.6f, NodeReach = 40, StartReach = 26, CrowdReach = 70, CrowdTime = 0.8f, CrossGap = 0.45f, FarBehind = 170;
	/// <summary>How long one without a clip takes, at least.</summary>
	const float ShortHop = 0.5f, HopHeight = 18;

	int _aim = -1;
	bool _aimIsStraight;
	TimeUntil _aimLeft = 0;
	TimeSince _sinceFar;
	PathNodes.Field _field;
	BarredWindow _ahead;

	bool _crosses, _walksOver;
	Vector3 _crossFrom, _crossTo, _crossOffset;
	ZombieClip _crossClip;
	float _crossTime, _crossLength;

	/// <summary>Whether it's in the middle of a jump or climb.</summary>
	internal bool IsCrossing => _crosses;
	/// <summary>Whether it's going by the map's own ways right now, for testing.</summary>
	internal bool HasWay => _aim >= 0;

	static PathNodes Nodes => ZombiesMode.Current?.Nodes;

	/// <summary>Look where to go next to get somewhere.</summary>
	/// <returns>False if there's nothing in between, or this map has no ways of its own.</returns>
	bool FindWay( Vector3 goal, object who )
	{
		_ahead = null;
		if ( Nodes is not { } nodes || nodes.To( goal, who ) is not { } field )
		{
			_aim = -1;
			return false;
		}
		var offset = goal - WorldPosition;
		if ( offset.WithZ( 0 ).Length < DirectReach && MathF.Abs( offset.z ) < DirectLevel && nodes.CanWalk( WorldPosition, goal ) )
		{
			_aim = -1;
			return false;
		}
		if ( _aim < 0 || _aimLeft || _field != field || nodes[_aim].Distance( WorldPosition ) < NodeReach )
		{
			_aim = nodes.Choose( _field = field, WorldPosition, NodeReach, out _aimIsStraight );
			_aimLeft = AimTime;
		}
		if ( _aim < 0 ) return false;
		if ( (nodes[_aim] - WorldPosition).WithZ( 0 ).Length > CrowdReach ) _sinceFar = 0;
		if ( nodes.IsCrossing( _aim, field.Next[_aim] ) && nodes[_aim].Distance( WorldPosition ) < FarBehind ) _ahead = nodes.WindowAt( _aim );
		return true;
	}

	/// <summary>Go there, and over whatever is in between.</summary>
	void TakeWay()
	{
		// The map may have changed since it looked
		if ( Nodes is not { } nodes || _aim >= nodes.Count || _aim >= _field.Next.Length )
		{
			_aim = -1;
			return;
		}
		var place = nodes[_aim];
		float left = (place - WorldPosition).WithZ( 0 ).Length;
		if ( nodes.IsCrossing( _aim, _field.Next[_aim] ) )
		{
			if ( left < StartReach || left < CrowdReach && _sinceFar > CrowdTime )
			{
				Movement.Stop();
				if ( !nodes.TakeTurn( _aim, CrossGap ) ) return;
				var end = nodes[_field.Next[_aim]];
				Cross( place, end, CrossClip( nodes.MoveAt( _aim ), end.z - place.z ), false );
				return;
			}
		}
		else if ( _aimIsStraight || IsCaught( place, left ) )
		{
			Cross( WorldPosition, place, null, true );
			return;
		}
		Movement.MoveTo( Movement.ProjectPoint( place ) ?? place, 6, Stride );
	}

	const float CaughtTime = 0.8f, CaughtStep = 3, CaughtReach = 260;
	Vector3 _wasAt;
	TimeSince _sinceStep = 0;

	/// <summary>Whether the engine doesn't know how to go on, although nothing is in the way.</summary>
	bool IsCaught( Vector3 place, float left )
	{
		if ( WorldPosition.Distance( _wasAt ) > CaughtStep ) (_wasAt, _sinceStep) = (WorldPosition, 0);
		if ( _sinceStep < CaughtTime || left > CaughtReach ) return false;
		_sinceStep = 0;
		var knee = Vector3.Up * 30;
		return !Scene.Trace.Ray( WorldPosition + knee, place + knee ).Radius( 6 ).WithTag( "world" ).WithoutTags( "bolt" ).Run().Hit && !Scene.GetAllComponents<WarZombie>().Any( x => x != this && x.WorldPosition.Distance( WorldPosition ) < 40 && x.WorldPosition.Distance( place ) < left );
	}

	/// <summary>The ground at a place. The game has some of its places above that.</summary>
	Vector3 GroundAt( Vector3 place ) => Scene.Trace.Ray( place + Vector3.Up * 30, place - Vector3.Up * 60 ).WithTag( "world" ).WithoutTags( "nonav" ).Run() is { Hit: true, StartedSolid: false } floor ? floor.HitPosition : place;

	void Cross( Vector3 from, Vector3 to, ZombieClip clip, bool walks )
	{
		(from, to) = (GroundAt( from ), GroundAt( to ));
		// The engine's floor keeps clear of what lies about
		if ( Scene.NavMesh.GetClosestPoint( to, 16 ) is { } clear ) to = clear;
		(_crosses, _walksOver, _crossFrom, _crossTo, _crossClip, _crossTime, _crossOffset) = (true, walks, from, to, clip, 0, WorldPosition - from);
		_crossLength = clip?.Duration ?? MathF.Max( walks ? 0.05f : ShortHop, from.Distance( to ) / MathF.Max( Stride, 40 ) );
		Movement.Stop();
		Movement.Enabled = false;
		if ( GetComponent<NavMeshAgent>( true ) is { } agent ) agent.Enabled = false;
		Clip = (clip ?? _gait)?.Name;
	}

	/// <summary>Move along with the jump.</summary>
	void ActCrossing()
	{
		_crossTime += Time.Delta;
		float t = Math.Clamp( _crossTime / _crossLength, 0, 1 );
		var way = _crossTo - _crossFrom;
		var flat = way.WithZ( 0 );
		var turn = flat.Length > 1 ? Rotation.LookAt( flat ) : WorldRotation;
		WorldRotation = Rotation.Slerp( WorldRotation, turn, MathF.Min( 1, Time.Delta * 10 ) );
		var place = _crossFrom + turn * Along( t, flat.Length, way.z ) + _crossOffset * MathF.Max( 0, 1 - _crossTime / SettleTime );
		if ( _walksOver ) place = GroundAt( place );
		WorldPosition = place;
		Hold( true );
		if ( t < 1 ) return;
		_crosses = false;
		_aim = -1;
		WalkAgain();
	}

	/// <summary>How far it is, with the animation stretched to where it has to end.</summary>
	Vector3 Along( float t, float length, float rise )
	{
		if ( _crossClip is not { Way.Count: > 1 } clip ) return new( length * t, 0, rise * t + (_walksOver ? 0 : MathF.Sin( t * MathF.PI ) * HopHeight) );
		float step = t * (clip.Way.Count - 1);
		int at = Math.Min( (int)step, clip.Way.Count - 2 );
		var (now, whole) = (Vector3.Lerp( clip.Way[at], clip.Way[at + 1], step - at ) - clip.Way[0], clip.Way[^1] - clip.Way[0]);
		float x = whole.x > 8 ? now.x / whole.x * length : length * t;
		// Some leave the way down to gravity
		float z = whole.z * rise > 0 && MathF.Abs( whole.z ) > MathF.Abs( rise ) * 0.4f ? now.z / whole.z * rise : now.z + (rise - whole.z) * MathX.Clamp( (t - 0.25f) / 0.4f, 0, 1 );
		return new( x, now.y - whole.y * t, z );
	}

	/// <summary>
	/// Only the animation moves it. The engine would let it fall meanwhile, or knock it over when it brushes past a window's frame.
	/// </summary>
	void Hold( bool on )
	{
		if ( GetComponent<Rigidbody>( true ) is not { } body ) return;
		if ( body.MotionEnabled == on ) body.MotionEnabled = !on;
		// What it fell meanwhile only goes away once it can move again
		body.Velocity = 0;
		body.AngularVelocity = 0;
	}

	/// <summary>Let the engine move it again, from where it is now.</summary>
	void WalkAgain()
	{
		if ( (Scene.NavMesh.GetClosestPoint( WorldPosition, 24 ) ?? Scene.NavMesh.GetClosestPoint( WorldPosition, 60 )) is { } floor ) WorldPosition = floor;
		Hold( false );
		if ( GetComponent<NavMeshAgent>( true ) is { } agent )
		{
			agent.Enabled = true;
			agent.SetAgentPosition( WorldPosition );
		}
		if ( Movement.IsValid() ) Movement.Enabled = true;
		_nextPath = 0;
	}

	const string ClipStart = "ai_zombie_";

	/// <summary>The clip for a jump, or else one that goes about as far up or down.</summary>
	internal ZombieClip CrossClip( string move, float rise )
	{
		if ( Crossings.Count == 0 ) return null;
		if ( IsHound )
		{
			// Their names say how high it goes
			string way = MathF.Abs( rise ) < 24 ? "run_jump_window_" : rise > 0 ? "traverse_up_" : "traverse_down_";
			return Crossings.Where( x => x.Name.Contains( way ) ).MinBy( x => MathF.Abs( x.Name.Split( '_' )[^1].ToInt() - MathF.Abs( rise ) ) );
		}
		ZombieClip Named( string name ) => Crossings.FirstOrDefault( x => x.Name == ClipStart + name );
		if ( move is null || move.Contains( "wall_hop" ) )
			return IsCrawling ? Named( "traverse_crawl_v1" ) : Named( (_gait is null ? 0 : PaceOf( _gait )) switch { 2 => Game.Random.FromArray( new[] { "traverse_v6", "traverse_v7" } ), 1 => "traverse_v5", _ => Game.Random.FromArray( new[] { "traverse_v1", "traverse_v2" } ) } );
		if ( move.Contains( "jump_up" ) ) return Named( IsCrawling ? "crawl_jump_up_2_climb" : "jump_up_2_climb" );
		string start = $"{ClipStart}{(IsCrawling ? "crawl_" : "")}jump_down_";
		// The name says how deep it goes
		float depth = int.TryParse( move.Split( '_' )[^1], out int told ) ? told : MathF.Abs( rise );
		return Crossings.Where( x => x.Name.StartsWith( start ) && int.TryParse( x.Name[start.Length..], out _ ) ).MinBy( x => MathF.Abs( x.Name[start.Length..].ToInt() - depth ) );
	}
}

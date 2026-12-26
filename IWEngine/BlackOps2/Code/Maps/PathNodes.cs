using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>
/// The ways that the original zombies go by: places with links between them, some of which are jumps, climbs or drops.
/// Only the host needs it. The way to a player is found once for everyone who is after them.
/// </summary>
sealed class PathNodes
{
	/// <summary>How far from a place someone can be to begin or end there, and how much higher or lower.</summary>
	const float Reach = 320, Level = 60, GoalLevel = 90;
	/// <summary>How long a way stays good, and how far its goal may move until then.</summary>
	const float Fresh = 0.5f, Stale = 3, Moved = 40;
	const int GoalTries = 12, GoalNodes = 6, StartTries = 6;
	/// <summary>Barriers are looked for at these heights.</summary>
	static float[] Heights => [22, 48];
	const float Chest = 38, MostAbove = 150;

	/// <summary>How far it still is from every place, and where to go next.</summary>
	public sealed class Field
	{
		public float[] Costs;
		public int[] Next;
		public Vector3 Goal;
		public RealTimeSince Age;
		public int Doors;
	}

	readonly Scene _scene;
	readonly Vector3[] _places;
	readonly bool[] _starts, _ends;
	readonly List<(int From, float Cost, Barrier Door)>[] _into;
	readonly Dictionary<int, string> _moves = [];
	readonly Dictionary<int, BarredWindow> _windows = [];
	readonly Dictionary<int, TimeUntil> _busy = [];
	readonly Dictionary<object, Field> _fields = [];
	readonly Barrier[] _barriers;
	bool _ready;

	public int Count => _places.Length;
	public Vector3 this[int node] => _places[node];

	/// <param name="jumps">Those that are there in this way of playing, with the game's names for how to do them.</param>
	/// <param name="extra">Ways in that the game has none for.</param>
	public PathNodes( Scene scene, ZoneNode[] nodes, (Vector3 From, Vector3 To, string Move)[] jumps, (Vector3 From, Vector3 To)[] extra )
	{
		_scene = scene;
		int count = nodes.Length + extra.Length * 2;
		_places = nodes.Select( x => new Vector3( x.X, x.Y, x.Z ) ).Concat( extra.SelectMany( x => new[] { x.From, x.To } ) ).ToArray();
		_starts = new bool[count];
		_ends = new bool[count];
		_into = Enumerable.Range( 0, count ).Select( _ => new List<(int, float, Barrier)>() ).ToArray();
		for ( int i = 0; i < nodes.Length; i++ )
		{
			_starts[i] = nodes[i].IsStart;
			_ends[i] = nodes[i].IsEnd;
			foreach ( var (to, cost) in nodes[i].Links )
			{
				if ( nodes[i].IsStart && nodes[to].IsEnd )
				{
					var known = jumps.FirstOrDefault( x => x.From.Distance( _places[i] ) < 8 && x.To.Distance( _places[to] ) < 8 );
					// Lifts take theirs along, and others belong to another way of playing
					if ( known.Move is null ) continue;
					_moves[i] = known.Move;
				}
				_into[to].Add( (i, cost, null) );
			}
		}
		for ( int i = 0; i < extra.Length; i++ )
		{
			int from = nodes.Length + i * 2, to = from + 1;
			_starts[from] = _ends[to] = true;
			_moves[from] = "zm_mantle_over_40";
			_into[to].Add( (from, _places[from].Distance( _places[to] ), null) );
			for ( int k = 0; k < nodes.Length; k++ )
			{
				if ( _places[k].Distance( _places[from] ) is < 200 and var near && MathF.Abs( _places[k].z - _places[from].z ) < Level && _places[k].Distance( _places[to] ) > near ) _into[from].Add( (k, near, null) );
				if ( _places[k].Distance( _places[to] ) is < 200 and var after && MathF.Abs( _places[k].z - _places[to].z ) < Level && _places[k].Distance( _places[from] ) > after ) _into[k].Add( (to, after, null) );
			}
		}
		_barriers = scene.GetAllComponents<Barrier>().ToArray();
	}

	/// <summary>Get everything ready once the map is solid.</summary>
	void Prepare()
	{
		_ready = true;
		for ( int i = 0; i < Count; i++ ) _places[i] = Settle( _places[i] );
		var windows = _scene.GetAllComponents<BarredWindow>().ToArray();
		for ( int to = 0; to < _into.Length; to++ )
			foreach ( var (from, _, _) in _into[to] )
				if ( _starts[from] && _ends[to] && windows.FirstOrDefault( x => x.Crosses( _places[from], _places[to] ) ) is { } window ) _windows[from] = window;
		FindDoors();
	}

	/// <summary>The game has its places somewhere above the ground, and drops them when it starts.</summary>
	Vector3 Settle( Vector3 place )
	{
		foreach ( var hit in _scene.Trace.Ray( place + Vector3.Up * 12, place - Vector3.Up * MostAbove ).WithTag( "world" ).WithoutTags( "nonav" ).RunAll().OrderBy( x => x.Distance ) )
			if ( hit.Hit && !hit.StartedSolid && !(hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<Barrier>() is not null) ) return hit.HitPosition;
		return place;
	}

	public bool IsCrossing( int from, int to ) => from >= 0 && to >= 0 && _starts[from] && _ends[to];
	public string MoveAt( int from ) => _moves.GetValueOrDefault( from );
	public BarredWindow WindowAt( int from ) => _windows.GetValueOrDefault( from );

	/// <summary>Whether it's someone's turn to jump there. The next one has to wait a little.</summary>
	public bool TakeTurn( int from, float gap )
	{
		if ( _busy.TryGetValue( from, out var left ) && !left ) return false;
		_busy[from] = gap;
		return true;
	}

	/// <summary>Find out which links go through doors and debris. All of them are shut when the map is new, or don't matter.</summary>
	void FindDoors()
	{
		var around = _barriers.Where( x => x.IsValid() && x.Plan is not null ).Select( x => (Door: x, Room: BBox.FromPoints( x.Plan.Parts.Select( y => y.At.Position ).Concat( x.Plan.Counters ) ).Grow( 200 )) ).ToArray();
		for ( int to = 0; to < _into.Length; to++ )
			for ( int i = 0; i < _into[to].Count; i++ )
			{
				var (from, cost, _) = _into[to][i];
				var whole = BBox.FromPoints( [_places[from], _places[to]] );
				if ( !around.Any( x => x.Room.Overlaps( whole ) ) ) continue;
				var door = Heights.Select( x => DoorBetween( _places[from] + Vector3.Up * x, _places[to] + Vector3.Up * x ) ).FirstOrDefault( x => x is not null );
				if ( door is not null ) _into[to][i] = (from, cost, door);
			}
	}

	Barrier DoorBetween( Vector3 from, Vector3 to )
	{
		foreach ( var hit in _scene.Trace.Ray( from, to ).WithTag( "world" ).RunAll() )
			if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<Barrier>() is { } door ) return door;
		return null;
	}

	bool IsClear( Vector3 from, Vector3 to ) => !_scene.Trace.Ray( from + Vector3.Up * Chest, to + Vector3.Up * Chest ).WithTag( "world" ).WithoutTags( "nonav" ).Run().Hit;

	/// <summary>The ways to a player or whatever else zombies are after, or null if there's no place of ours near it.</summary>
	/// <param name="who">Whoever asks for the same one gets the same answer for a while.</param>
	public Field To( Vector3 goal, object who )
	{
		if ( !_ready ) Prepare();
		int doors = _barriers.Count( x => x.IsValid() && x.IsOpen );
		if ( _fields.TryGetValue( who, out var known ) && known.Doors == doors && known.Age < Stale && (known.Age < Fresh || known.Goal.Distance( goal ) < Moved) ) return known.Costs is null ? null : known;
		if ( _fields.Count > 16 ) _fields.Clear();
		var field = _fields[who] = new() { Goal = goal, Age = 0, Doors = doors };
		var near = Enumerable.Range( 0, Count ).Where( x => MathF.Abs( _places[x].z - goal.z ) < GoalLevel && !_starts[x] ).Select( x => (Node: x, Far: _places[x].Distance( goal )) ).Where( x => x.Far < Reach ).OrderBy( x => x.Far ).Take( GoalTries ).ToArray();
		var seen = near.Where( x => IsClear( _places[x.Node], goal ) ).Take( GoalNodes ).ToArray();
		if ( seen.Length == 0 ) seen = near.Take( 1 ).ToArray();
		if ( seen.Length == 0 ) return null;

		field.Costs = new float[Count];
		field.Next = new int[Count];
		Array.Fill( field.Costs, float.PositiveInfinity );
		Array.Fill( field.Next, -1 );
		var open = new PriorityQueue<int, float>();
		foreach ( var (node, far) in seen )
		{
			field.Costs[node] = far;
			open.Enqueue( node, far );
		}
		while ( open.TryDequeue( out int node, out float cost ) )
		{
			if ( cost > field.Costs[node] ) continue;
			foreach ( var (from, length, door) in _into[node] )
			{
				if ( door.IsValid() && !door.IsOpen || cost + length >= field.Costs[from] ) continue;
				field.Costs[from] = cost + length;
				field.Next[from] = node;
				open.Enqueue( from, cost + length );
			}
		}
		return field;
	}

	/// <summary>How far it is on foot from somewhere, or infinite if there's no way.</summary>
	public float CostFrom( Field field, Vector3 place )
	{
		float best = float.PositiveInfinity;
		for ( int i = 0; i < Count; i++ )
			if ( MathF.Abs( _places[i].z - place.z ) < Level && _places[i].Distance( place ) is < Reach and var far ) best = MathF.Min( best, far + field.Costs[i] );
		return best;
	}

	/// <summary>Whether it's possible to walk there without a detour.</summary>
	public bool CanWalk( Vector3 from, Vector3 to )
	{
		if ( _scene.NavMesh.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = from, Target = to } ) is not { IsValid: true, Status: Sandbox.Navigation.NavMeshPathStatus.Complete } path ) return false;
		float length = 0;
		for ( int i = 1; i < path.Points.Count; i++ ) length += path.Points[i].Position.Distance( path.Points[i - 1].Position );
		return length < from.Distance( to ) * 1.3f + 24;
	}

	/// <summary>The best place to go to from somewhere: as far ahead as one can walk straight to, but not past a jump.</summary>
	/// <param name="close">How close counts as there.</param>
	/// <param name="straight">Whether the engine doesn't know that way, though the game does.</param>
	public int Choose( Field field, Vector3 at, float close, out bool straight )
	{
		straight = false;
		var found = new List<(int Node, float Score)>();
		for ( int i = 0; i < Count; i++ )
		{
			if ( float.IsInfinity( field.Costs[i] ) || MathF.Abs( _places[i].z - at.z ) > Level || _places[i].Distance( at ) is var far && far > Reach ) continue;
			int node = i;
			if ( far < close && !IsCrossing( i, field.Next[i] ) )
			{
				// Nothing is between here and the goal any more
				if ( field.Next[i] < 0 ) continue;
				node = field.Next[i];
			}
			// A little for the one that's further ahead
			found.Add( (node, _places[node].Distance( at ) * 0.95f + field.Costs[node]) );
		}
		var best = found.OrderBy( x => x.Score ).Select( x => x.Node ).Distinct().Take( StartTries ).ToArray();
		foreach ( int node in best ) if ( CanWalk( at, _places[node] ) ) return node;
		foreach ( int node in best )
			if ( IsClear( at, _places[node] ) )
			{
				straight = true;
				return node;
			}
		return -1;
	}
}

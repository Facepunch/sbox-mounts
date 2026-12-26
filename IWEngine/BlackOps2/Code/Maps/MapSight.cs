using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>
/// Only shows the parts of a map that can be seen, the way the game does: its rooms are joined by openings, and whatever
/// is in rooms that can't be seen through those isn't drawn. Small things also go when they're far away.
/// </summary>
[Hide]
public sealed class MapSight : Component, Component.ExecuteInEditor
{
	/// <summary>How far one can move before it's looked at again, and how close to an opening everything behind it counts.</summary>
	const float Step = 6, Doorway = 20, Slack = 3;
	/// <summary>If it takes more openings than this, everything is shown.</summary>
	const int MostOpenings = 6000, MostDeep = 40;
	/// <summary>A little further than in the original, whose screens were smaller.</summary>
	const float FarScale = 1.3f, FarRoom = 1.06f;
	/// <summary>Distances are looked at in this many turns.</summary>
	const int Turns = 6;

	sealed class Thing
	{
		public ModelRenderer Renderer;
		public Vector3 At;
		/// <summary>How far away it's still there, or 0 if that doesn't matter.</summary>
		public float Far;
		/// <summary>How many of its rooms can be seen.</summary>
		public int Seen;
		public bool IsFar, IsHidden;
	}

	readonly record struct Side( Vector3 Normal, float Distance );

	internal ZoneCells Rooms { get; set; }
	readonly List<Thing> _things = [];
	readonly List<Thing> _distant = [];
	List<Thing>[] _in = [];
	Vector3[][][] _openings = [];
	bool[] _seen = [], _next = [], _path = [];
	Vector3? _from;
	int _turn, _count;

	/// <summary>Whether it's on. Everything shows if it isn't, for testing.</summary>
	[ConVar( "bo2.culling", ConVarFlags.Saved )] public static bool IsOn { get; set; } = true;
	bool _works;

	internal int RoomsSeen => _seen.Count( x => x );
	internal int Hidden => _things.Count( x => x.IsHidden );

	/// <param name="rooms">Those it's in. It always shows if there are none.</param>
	internal void Add( ModelRenderer renderer, int[] rooms, float far = 0 )
	{
		if ( Rooms is not { All.Length: > 0 } all || rooms.Length == 0 && far <= 0 ) return;
		if ( _in.Length == 0 )
		{
			_in = all.All.Select( _ => new List<Thing>() ).ToArray();
			_openings = all.All.Select( x => x.Portals.Select( y => Enumerable.Range( 0, y.Corners.Length / 3 ).Select( i => new Vector3( y.Corners[i * 3], y.Corners[i * 3 + 1], y.Corners[i * 3 + 2] ) ).ToArray() ).ToArray() ).ToArray();
			(_seen, _next, _path) = (new bool[_in.Length], new bool[_in.Length], new bool[_in.Length]);
		}
		var thing = new Thing { Renderer = renderer, At = renderer.WorldPosition, Far = far * FarScale, Seen = rooms.Length == 0 ? 1 : 0 };
		_things.Add( thing );
		if ( far > 0 ) _distant.Add( thing );
		foreach ( int room in rooms )
		{
			_in[room].Add( thing );
			if ( _seen[room] ) thing.Seen++;
		}
	}

	protected override void OnPreRender()
	{
		if ( _in.Length == 0 || Scene.Camera is not { } camera ) return;
		if ( !IsOn )
		{
			if ( _works ) foreach ( var thing in _things ) Show( thing, true );
			_works = false;
			return;
		}
		var eye = camera.WorldPosition;
		if ( !_works ) _from = null;
		if ( _from is not { } from || from.Distance( eye ) > Step ) Look( eye );
		if ( !_works )
		{
			_works = true;
			foreach ( var thing in _things ) Update( thing, eye );
			return;
		}
		_turn = (_turn + 1) % Turns;
		for ( int i = _turn; i < _distant.Count; i += Turns ) Update( _distant[i], eye );
	}

	static void Update( Thing thing, Vector3 eye )
	{
		if ( thing.Far > 0 ) thing.IsFar = thing.At.Distance( eye ) > (thing.IsFar ? thing.Far : thing.Far * FarRoom);
		Show( thing, thing.Seen > 0 && !thing.IsFar );
	}

	static void Show( Thing thing, bool shows )
	{
		if ( thing.IsHidden != shows || !thing.Renderer.IsValid() || thing.Renderer.SceneObject is not { } drawn || !drawn.IsValid() ) return;
		drawn.RenderingEnabled = shows;
		thing.IsHidden = !shows;
	}

	/// <summary>Find out which rooms can be seen from somewhere.</summary>
	void Look( Vector3 eye )
	{
		_from = eye;
		int room = Rooms.Find( eye.x, eye.y, eye.z );
		// Someone who flies through walls keeps what they saw, and those outside of the map see all of it
		if ( room < 0 && _works && Rooms.All.Any( x => IsIn( x, eye ) ) ) return;
		Array.Clear( _next );
		_count = 0;
		if ( room >= 0 )
		{
			_next[room] = true;
			Follow( room, eye, [], 0 );
		}
		if ( room < 0 || _count > MostOpenings )
		{
			Array.Fill( _next, true );
			Array.Clear( _path );
		}
		for ( int i = 0; i < _seen.Length; i++ )
		{
			if ( _seen[i] == _next[i] ) continue;
			_seen[i] = _next[i];
			foreach ( var thing in _in[i] )
			{
				thing.Seen += _seen[i] ? 1 : -1;
				if ( _works && (thing.Seen == 0 || thing.Seen == 1 && _seen[i]) ) Update( thing, eye );
			}
		}
	}

	static bool IsIn( ZoneCell room, Vector3 at ) => at.x > room.Low[0] && at.y > room.Low[1] && at.z > room.Low[2] && at.x < room.High[0] && at.y < room.High[1] && at.z < room.High[2];

	/// <param name="view">The sides of what can be seen through the openings so far. It's everything if there are none.</param>
	void Follow( int room, Vector3 eye, Side[] view, int deep )
	{
		if ( deep > MostDeep ) return;
		_path[room] = true;
		var portals = Rooms.All[room].Portals;
		for ( int i = 0; i < portals.Length && _count <= MostOpenings; i++ )
		{
			int to = portals[i].To;
			if ( _path[to] ) continue;
			_count++;
			var corners = _openings[room][i];
			if ( IsClose( corners, eye ) )
			{
				_next[to] = true;
				Follow( to, eye, view, deep + 1 );
				continue;
			}
			foreach ( var side in view )
			{
				corners = Cut( corners, side );
				if ( corners.Length < 3 ) break;
			}
			if ( corners.Length < 3 ) continue;
			_next[to] = true;
			Follow( to, eye, ViewThrough( corners, eye ), deep + 1 );
		}
		_path[room] = false;
	}

	/// <summary>Whether someone is about to go through an opening.</summary>
	static bool IsClose( Vector3[] corners, Vector3 eye )
	{
		var normal = Vector3.Cross( corners[1] - corners[0], corners[2] - corners[0] ).Normal;
		return MathF.Abs( Vector3.Dot( normal, eye - corners[0] ) ) < Doorway && BBox.FromPoints( corners ).Grow( Doorway ).Contains( eye );
	}

	static Side[] ViewThrough( Vector3[] corners, Vector3 eye )
	{
		var middle = corners.Aggregate( ( a, b ) => a + b ) / corners.Length;
		var sides = new List<Side>( corners.Length );
		for ( int i = 0; i < corners.Length; i++ )
		{
			var normal = Vector3.Cross( corners[i] - eye, corners[(i + 1) % corners.Length] - eye );
			if ( normal.Length < 0.01f ) continue;
			normal = normal.Normal;
			if ( Vector3.Dot( normal, middle - eye ) < 0 ) normal = -normal;
			sides.Add( new( normal, Vector3.Dot( normal, eye ) - Slack ) );
		}
		return sides.ToArray();
	}

	/// <summary>What's left of an opening on the inner side.</summary>
	static Vector3[] Cut( Vector3[] corners, Side side )
	{
		bool cut = false;
		foreach ( var corner in corners ) cut |= Vector3.Dot( side.Normal, corner ) < side.Distance;
		if ( !cut ) return corners;
		var left = new List<Vector3>( corners.Length + 1 );
		for ( int i = 0; i < corners.Length; i++ )
		{
			var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
			float before = Vector3.Dot( side.Normal, a ) - side.Distance, after = Vector3.Dot( side.Normal, b ) - side.Distance;
			if ( before >= 0 ) left.Add( a );
			if ( before >= 0 != after >= 0 ) left.Add( Vector3.Lerp( a, b, before / (before - after) ) );
		}
		return left.ToArray();
	}
}

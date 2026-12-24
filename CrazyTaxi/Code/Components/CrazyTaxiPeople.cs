using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// The people on the pavements: groups of them, on ground one can stand on. They're there as far as the map is shown; in the
/// game only within 1500 units, up to 70 people in the Arcade and 50 in the Original. They stand about, and jump aside for a vehicle.
/// Everyone sees their own.
/// </summary>
public sealed class CrazyTaxiPeople : Component, Component.ExecuteInEditor
{
	[Property] public int Stage { get; set; }
	/// <summary>Knows which part of the city the viewer is in.</summary>
	[Property] public CrazyTaxiSight Sight { get; set; }

	const float TickLength = 1 / 60f;
	/// <summary>How near a group comes, its people do, and how far off it goes (0x005A0908, 0x0059F950, 0x005A0390).</summary>
	const float GroupNear = 1500, PersonNear = 1000, Gone = 1200;
	/// <summary>From here on a person is one flat model (0x005A0340 by 0x0059F9A8).</summary>
	const float Flat = 600;
	/// <summary>How far to the side of a vehicle's way they leap (0x0059FA0C). The game also shoves them out to 25 units from it, left out on purpose.</summary>
	const float Lane = 20;
	const float Units = 65536 / (2 * MathF.PI);

	sealed class Crowd
	{
		public int Index, Missing;
		public People.Group Group;
		public readonly List<Person> People = new();
	}

	sealed class Person
	{
		public int Character, Movement, Frame;
		public Vector3 At, Way, Up;
		public float Yaw;
		public bool Diving;
		public float Step;
		public FigureObject Figure;
		/// <summary>0 not yet, 1 flat, 2 in full.</summary>
		public int Shown;
	}

	People _data;
	CrazyTaxiMount _mount;
	Ground _ground;
	readonly Dictionary<int, Transform[][]> _movements = new();
	readonly List<Crowd> _crowds = new();
	/// <summary>By group: whether it's there.</summary>
	bool[] _there;
	readonly List<(Vector3 At, Vector3 Velocity)> _vehicles = new();
	uint _random = 1;
	int _character, _movement, _movementOf, _count, _ticks;
	float _owed;
	Transform? _editor;

	/// <summary>How many people there are now.</summary>
	public int Count => _count;

	protected override void DrawGizmos()
	{
		if ( Scene.IsEditor ) _editor = new Transform( Gizmo.Camera.Position, Gizmo.Camera.Rotation );
	}

	protected override void OnDisabled()
	{
		foreach ( var crowd in _crowds ) foreach ( var person in crowd.People ) Remove( person );
		_crowds.Clear();
		_count = 0;
		_data = null;
	}

	bool Load()
	{
		if ( _data is not null ) return true;
		_mount = CrazyTaxiMount.Current;
		if ( _mount is null || !Sight.IsValid() ) return false;
		_data = People.Read( _mount.Exe, Stage, Sight.Starts.Count - 1, _mount.MotionFile() );
		_movements.Clear();
		_ground = new Ground( _mount.Exe, _mount.ColFile( Stage ) );
		_there = new bool[_data.Groups.Length];
		return true;
	}

	protected override void OnUpdate()
	{
		if ( (Scene.IsEditor ? _editor : Scene.Camera?.WorldTransform) is not { } eye || !Load() ) return;
		var from = Conv.Game( eye.Position );
		_owed = MathF.Min( _owed + Time.Delta, 4 * TickLength );
		if ( _owed < TickLength ) return;
		if ( _count > 0 ) Vehicles( Scene, _vehicles );
		for ( ; _owed >= TickLength; _owed -= TickLength ) Tick( from, Conv.Game( eye.Rotation.Forward ) );
		foreach ( var crowd in _crowds ) foreach ( var person in crowd.People ) Show( person, from );
	}

	/// <summary>The game's generator (0x0134EBC0): fifteen bits.</summary>
	int Random()
	{
		_random = _random * 0x41C64E6D + 0x3039;
		return (int)(_random >> 16 & 0x7FFF);
	}

	void Tick( Vector3 from, Vector3 look )
	{
		_ticks++;
		// Like the game, or everyone as far as the map is shown, whichever way one looks
		bool all = Sight.IsValid() && !Sight.LikeTheGame;
		float groupNear = CrazyTaxiSight.Reach( Sight, GroupNear ), personNear = CrazyTaxiSight.Reach( Sight, PersonNear ), gone = all ? groupNear + 100 : Gone;
		for ( int i = _crowds.Count - 1; i >= 0; i-- )
		{
			var crowd = _crowds[i];
			float far = crowd.Group.At.Distance( from );
			// It came at up to 1500, so it goes past that when nobody was near enough to be there yet
			if ( far <= (all || crowd.People.Count > 0 ? gone : groupNear) )
			{
				if ( crowd.Missing > 0 && (all ? ((_ticks + crowd.Index) & 15) == 0 : far < personNear && Ahead( crowd.Group.At, from, look )) )
					for ( int tries = 0; tries < 6 && crowd.Missing > 0; tries++ ) if ( Create( crowd, all ) ) crowd.Missing--;
				foreach ( var person in crowd.People ) Move( person );
				continue;
			}
			foreach ( var person in crowd.People ) Remove( person );
			_count -= crowd.People.Count;
			_there[crowd.Index] = false;
			_crowds.RemoveAt( i );
		}

		if ( all )
		{
			for ( int index = 0; index < _data.Groups.Length; index++ )
				if ( !_there[index] && _data.Groups[index].At.DistanceSquared( from ) <= groupNear * groupNear ) Come( index );
			return;
		}
		int place = Sight.Place;
		if ( place < 0 || place >= _data.Places.Length ) return;
		foreach ( int index in _data.Places[place] )
		{
			if ( _count >= _data.Most ) return;
			var group = _data.Groups[index];
			if ( group.At.DistanceSquared( from ) > GroupNear * GroupNear || _there[index] || !Ahead( group.At, from, look ) ) continue;
			Come( index );
		}
	}

	void Come( int index )
	{
		_there[index] = true;
		_crowds.Add( new Crowd { Index = index, Group = _data.Groups[index], Missing = _data.Groups[index].Count } );
	}

	static bool Ahead( Vector3 at, Vector3 from, Vector3 look ) => Vector3.Dot( at - from, look ) > 0;

	bool Create( Crowd crowd, bool all )
	{
		if ( !all && _count >= _data.Most ) return false;
		var group = crowd.Group;
		int scatter = Math.Max( group.Scatter, 1 );
		var at = group.At + new Vector3( Random() % (2 * scatter) - scatter, 0, Random() % (2 * scatter) - scatter );
		var (height, surface, up) = _ground.Under( at );
		// Pavement of one kind or another; indoors (FUN_004DD890) the station's floors
		bool indoors = Stage == 2 && crowd.Index is (>= 0x1E6 and <= 0x1EA) or (>= 0x1F6 and <= 0x1F8) or (>= 0x276 and <= 0x27F) or (>= 0x2DD and <= 0x2E0) or (>= 0x312 and <= 0x314) or 0x24E or 0x24F or 0x2AF or 0x2F0;
		if ( Stage == 2 && indoors ? surface <= 0x10 || surface == 0x15 : surface is not (3 or 5 or 9 or 10) ) return false;

		// Some come and go the other way
		bool back = (Random() & 1) == 0;
		var person = new Person { Character = _character, At = at.WithY( height ), Up = up, Yaw = (group.Heading + (back ? 0x8000 : 0)) / Units };
		_character = Stage == 1 && crowd.Index is >= 0xA1 and <= 0xB6 ? 12 + (Random() & 3) : _character >= People.Everyday ? 0 : (_character + 1) % People.Everyday;
		Stand( person );
		person.Figure = new FigureObject( Scene.SceneWorld, _mount, Stage, _data.Parts( person.Character ), _data.Far( person.Character ) );
		crowd.People.Add( person );
		_count++;
		return true;
	}

	/// <summary>The next way of standing about (FUN_004DD7F0).</summary>
	void Stand( Person person )
	{
		person.Diving = false;
		person.Frame = 0;
		if ( person.Character is 7 or 8 or >= 12 )
		{
			_movementOf = (_movementOf + 1) % 20;
			if ( _movementOf == 4 ) _movementOf = 12;
			person.Movement = _movementOf;
		}
		else person.Movement = _movement = (_movement + 1) % 14;
	}

	static void Remove( Person person ) => person.Figure.Delete();

	/// <summary>
	/// What they jump aside for. In the game that's the taxi; here it's anything physical that drives, so neither the map's
	/// own props nor someone on foot. One that stands or creeps counts while someone sits in it, and looks along its body.
	/// </summary>
	internal static void Vehicles( Scene scene, List<(Vector3 At, Vector3 Velocity)> found )
	{
		found.Clear();
		if ( scene.IsEditor ) return;
		foreach ( var body in scene.GetAllComponents<Rigidbody>() )
		{
			if ( !body.Active || body.GameObject.Root.Name == "objects" || body.GetComponent<PlayerController>() is not null ) continue;
			var speed = Conv.Game( body.Velocity ) * TickLength;
			if ( speed.Length <= 0.5f )
			{
				if ( body.GetComponentInChildren<PlayerController>( true ) is null ) continue;
				speed = Conv.Game( body.WorldRotation.Forward ).Normal * MathF.Max( speed.Length, 0.001f );
			}
			found.Add( (Conv.Game( body.WorldPosition ), speed) );
		}
	}

	void Move( Person person )
	{
		int frames = Frames( person.Movement ).Length;
		person.Frame += person.Diving ? 2 : 1;
		if ( person.Diving && person.Frame >= frames ) Stand( person );
		else if ( !person.Diving ) person.Frame %= frames;

		foreach ( var (at, speed) in _vehicles )
		{
			var away = person.At - at;
			float far = away.Length;
			// Only those in its way: within 20 units to the side of where it's going, whether before or behind it
			float yaw = MathF.Atan2( speed.x, speed.z );
			var side = new Vector3( MathF.Cos( yaw ), 0, -MathF.Sin( yaw ) );
			float aside = Vector3.Dot( away, side );
			if ( person.Diving || MathF.Abs( aside ) >= Lane || far >= speed.Length * 15 + 50 ) continue;
			// To whichever side of it they're on, in one of two ways, over 80 units
			bool right = aside > 0;
			person.Diving = true;
			Effects.Play( Scene, _data.Screams[person.Character], Conv.Position( person.At ), PersonNear );
			person.Frame = 0;
			person.Movement = People.Dives + 2 * (Random() & 1) + (right ? 1 : 0);
			person.Yaw = yaw;
			person.Way = right ? side : -side;
			person.Step = 2 * 80f / (Frames( person.Movement ).Length + 1);
		}
		if ( !person.Diving ) return;
		var next = person.At + person.Way * person.Step;
		var (height, surface, up) = _ground.Under( next );
		// Not off the edge or into the water
		if ( surface is -1 or 2 ) return;
		person.At = next.WithY( height );
		person.Up = up;
	}

	Transform[][] Frames( int movement )
	{
		if ( _movements.TryGetValue( movement, out var frames ) ) return frames;
		return _movements[movement] = _data.Movement( movement ).Select( f => f.Select( p => new Transform( Conv.Position( p.At ),
			Rotation.LookAt( Conv.Direction( -p.Z ), Conv.Direction( p.Y ) ) ) ).ToArray() ).ToArray();
	}

	void Show( Person person, Vector3 from )
	{
		float far = person.At.DistanceSquared( from );
		if ( far >= Flat * Flat )
		{
			// From very far off it needn't turn to the viewer every tick
			if ( far < 4 * Flat * Flat || person.Shown != 1 || (_ticks + person.Movement) % 16 < 4 ) person.Figure.ShowFlat( person.At, from );
			person.Shown = 1;
			return;
		}
		person.Shown = 2;
		var frames = Frames( person.Movement );
		person.Figure.Show( new Transform( Conv.Position( person.At ), Conv.ObjectRotation( (int)(person.Yaw * Units), 0 ) ), frames[Math.Min( person.Frame, frames.Length - 1 )], person.Up );
	}
}

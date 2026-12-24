using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// The game's traffic. As in the game there are only cars near the viewer: they're put on the roads as the roads come into
/// range and taken away beyond. In the game that's 1100 units and a hundred cars; here it's as far as the map is shown
/// (<see cref="CrazyTaxiSight.Distance"/>), and what's far off is moved more cheaply. Car parks fill the same way. They follow their road, keep their distance, wait at the lights,
/// change lanes, slow for bends and use their blinkers. Everyone sees their own.
/// </summary>
public sealed partial class CrazyTaxiTraffic : Component, Component.ExecuteInEditor
{
	[Property] public int Stage { get; set; }
	[Property] public int Challenge { get; set; } = -1;
	/// <summary>Says how far off there's traffic.</summary>
	[Property] public CrazyTaxiSight Sight { get; set; }
	/// <summary>The most cars there are on the roads at once (the game: 100).</summary>
	[Property, Range( 0, 2000 )] public int Most { get; set; } = 1000;
	/// <summary>
	/// How busy the roads are. A run of the game starts at 3 and gets one busier every fifteen seconds, up to 23; crashes and
	/// the end of a fare take some off again (FUN_004A92E0, FUN_004A8A10). There are no runs here, so it stays as it's set.
	/// </summary>
	[Property, Range( 0, 23 )] public int Busy { get; set; } = 3;

	const float TickLength = 1 / 60f;
	/// <summary>How near the viewer there's traffic (0x005A0788), and how much further it may drive off (0x0059FD40).</summary>
	const float GameRadius = 1100, Leeway = 30;
	/// <summary>Nothing is put on a road nearer than this.</summary>
	const float Gap = GameRadius / 2;
	/// <summary>Up to here cars are solid, have a shadow and are stood on the ground every frame.</summary>
	const float Near = 1500;
	/// <summary>How long a car stands before it's stuck: three rounds of the lights, in ticks.</summary>
	const int Stuck = 3600;
	/// <summary>How far above its place a parked car looks for the ground (0x0059FB3C).</summary>
	const float Above = 30f;

	[Flags]
	enum State
	{
		/// <summary>It has picked its way off the end of the road: onto the fork, blinking one way or the other.</summary>
		Chosen = 1, Fork = 2, TurnLeft = 4, TurnRight = 8,
		/// <summary>Changing lanes, the one way or the other.</summary>
		LaneLeft = 16, LaneRight = 32,
	}

	sealed class Car
	{
		public int Type, Road, Point, Lane;
		/// <summary>Its number, and how long it has been standing.</summary>
		public int Id, Waited;
		/// <summary>For how many ticks it hasn't moved, whatever for.</summary>
		public int Still;
		/// <summary>Parked, but it may pull out.</summary>
		public bool Leaves;
		/// <summary>Someone's close by it.</summary>
		public bool Passing;
		/// <summary>It wants to stand still.</summary>
		public bool Stopping;
		public State State;
		/// <summary>A rival taxi, which drives faster.</summary>
		public bool Rival;
		public bool Parked;
		public Vector3 At, Target;
		public float Yaw, Speed, Throttle, Brake, Steer, Rolled;
		public Vector3 WasAt;
		public float WasYaw;
		public Vector3 Up = Vector3.Up;
		/// <summary>The ground under it, and that from its place on the road.</summary>
		public float Height, Lift;
		/// <summary>The car park it's in, or -1.</summary>
		public int Lot = -1;
		public int Turn;
		public bool Stood;
		/// <summary>It was beyond <see cref="GameRadius"/> the last tick.</summary>
		public bool Away;
		/// <summary>One too many, that goes when nobody's looking.</summary>
		public bool Extra;
		public readonly List<(ModelCollider Solid, CrazyTaxiShadowVolume Shadow)> Bodies = new();
		public GameObject Body;
		public GameObject Trailer;
		public float TrailerYaw, WasTrailerYaw;
		public Vector3 TrailerUp = Vector3.Up;
		public readonly List<(GameObject Wheel, bool OfTrailer)> Wheels = new();
		public readonly List<(ModelRenderer Left, ModelRenderer Right, Traffic.Kind Kind)> Lamps = new();
		public float TrailerHeight = float.NaN, TrailerLift;
		public Traffic.Kind Kind;
		/// <summary>It has been run into, and isn't back on its road.</summary>
		public Knocked Knock;
		/// <summary>A blast has thrown it, and it's the engine's for now.</summary>
		public Flight Flight;
		/// <summary>What ran into it last, and when.</summary>
		public PhysicsBody HitBy;
		public float HitAt;
	}

	/// <summary>Where a car stood that has pulled out.</summary>
	readonly record struct Left( int Lot, int Road, int Point, int Type, Vector3 At, float Yaw, Vector3 Up, State State, float Brake );
	readonly List<Left> _gaps = new();

	Traffic _data;
	CrazyTaxiMount _mount;
	readonly List<(Vector3 At, Vector3 Velocity)> _drivers = new();
	bool _onFoot;
	int _ids, _crashed;
	readonly List<Car> _cars = new();
	bool[][] _taken;
	uint[][] _near, _wasNear;
	int[] _lightTime;
	int[] _lightSide;
	uint _random = 1;
	float _owed;
	int _ticks, _frames, _onRoads;
	float _radius;
	bool[] _lots;
	/// <summary>Crazy Parking's floors, by height.</summary>
	(float First, double Second) _floors;
	Ground _ground;
	Transform? _editor;
	/// <summary>Which way the viewer looks.</summary>
	Vector3 _look;

	/// <summary>Crazy Parking, whose floors are thinner than the shadows are deep.</summary>
	bool Garage => Stage == 3 && Challenge == 13;

	/// <summary>How many cars there are now.</summary>
	public int Count => _cars.Count;

	protected override void DrawGizmos()
	{
		if ( Scene.IsEditor ) _editor = new Transform( Gizmo.Camera.Position, Gizmo.Camera.Rotation );
	}

	protected override void OnDisabled() => Clear();

	void Clear()
	{
		foreach ( var car in _cars ) { if ( car.Body.IsValid() ) car.Body.Destroy(); if ( car.Trailer.IsValid() ) car.Trailer.Destroy(); }
		_cars.Clear();
		_gaps.Clear();
		_onRoads = 0;
		_data = null;
	}

	bool Load()
	{
		if ( _data is not null ) return true;
		_mount = CrazyTaxiMount.Current;
		if ( _mount is null ) return false;
		_data = Traffic.Read( _mount.Exe, Stage, Challenge, _mount.SplFile( Stage ) );
		if ( _data is null ) { Enabled = false; return false; }
		_ground = new Ground( _mount.Exe, _mount.ColFile( Stage ), Challenge );
		_lots = new bool[_data.Lots.Count];
		_floors = (_mount.Exe.ReadF32( 0x005A04F0 ), BitConverter.UInt64BitsToDouble( _mount.Exe.ReadU32( 0x005A1090 ) | (ulong)_mount.Exe.ReadU32( 0x005A1094 ) << 32 ));
		_taken = _data.Roads.Select( r => new bool[r.Points.Length] ).ToArray();
		_near = _data.Roads.Select( _ => new uint[3] ).ToArray();
		_wasNear = _data.Roads.Select( _ => new uint[3] ).ToArray();
		_lightTime = _data.Lights.Select( _ => 600 ).ToArray();
		_lightSide = _data.Lights.Select( ( _, i ) => i & 1 ).ToArray();
		_ticks = 0;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( (Scene.IsEditor ? _editor : Scene.Camera?.WorldTransform) is not { } eye || !Load() ) return;
		Lost();
		var from = Conv.Game( eye.Position );
		_look = Conv.Game( eye.Rotation.Forward ).Normal;
		_owed = MathF.Min( _owed + Time.Delta, 4 * TickLength );
		if ( _owed >= TickLength ) CrazyTaxiPeople.Vehicles( Scene, _drivers );
		_onFoot = !Scene.IsEditor && _drivers.All( d => d.At.Distance( from ) > 150 );
		for ( ; _owed >= TickLength; _owed -= TickLength ) Tick( from );
		_frames++;
		foreach ( var car in _cars ) Show( car, _owed / TickLength, from );
	}

	/// <summary>The game's generator (0x013E12A0): fifteen bits.</summary>
	uint Random()
	{
		_random = _random * 0x41C64E6D + 0x3039;
		return _random >> 16 & 0x7FFF;
	}

	void Tick( Vector3 from )
	{
		_ticks++;
		_radius = CrazyTaxiSight.Reach( Sight, GameRadius );

		foreach ( var road in _taken ) System.Array.Clear( road, 0, road.Length );
		foreach ( var car in _cars )
		{
			if ( car.Flight is not null ) { foreach ( var (r, k) in car.Flight.Blocks ) _taken[r][k] = true; continue; }
			if ( car.Parked ) continue;
			_taken[car.Road][car.Point] = true;
			if ( car.Type > 9 ) TakeBehind( car, car.Trailer.IsValid() ? 4 : 1 );
		}
		Lights();
		Fill( from );
		Even( from );
		Lots( from );
		Refill( from );
		Collide();
		for ( int i = _cars.Count - 1; i >= 0; i-- )
		{
			var car = _cars[i];
			if ( car.At.y > -35000 && (car.Lot >= 0 ? _lots[car.Lot] : car.At.Distance( from ) < _radius + Leeway && !Turned( car, from ) && (car.Still < Stuck || Seen( car.At, from ))) )
			{
				if ( car.Flight is not null ) { Fly( car ); continue; }
				if ( !car.Parked ) Drive( car );
				else
				{
					if ( car.Knock is not null ) Slide( car );
					if ( car.Leaves && car.Knock is null or { Tipping: false, Resting: true } ) Leave( car, from );
				}
				Sounds( car, from );
				continue;
			}
			Remove( car );
			_cars.RemoveAt( i );
		}
	}

	/// <summary>The car parks (FUN_004A93F0): each is filled when it comes into range, and emptied when it's out.</summary>
	void Lots( Vector3 from )
	{
		// Crazy Parking has three floors, and the game only fills the one you're on (0x005A04F0, 0x005A1090)
		bool floors = Garage && Sight.IsValid() && Sight.LikeTheGame;
		int floor = from.y < _floors.First ? 0 : from.y < _floors.Second ? 1 : 2;
		for ( int l = 0; l < _lots.Length; l++ )
		{
			var lot = _data.Lots[l];
			bool there = floors ? l / 3 == floor : lot.Middle.Distance( from ) < _radius + Leeway + lot.Extra;
			if ( there && !_lots[l] )
				for ( int k = 0; k < lot.Spaces.Length; k++ )
				{
					var (mix, type, eighths, eitherWay) = Traffic.Space( lot.Rule, l, k );
					if ( (Random() & 7) >= eighths ) continue;
					var (at, heading) = lot.Spaces[k];
					// A little askew, and one way round or the other (FUN_004CDC40)
					int askew = (int)(Random() << 4);
					heading += askew & (eitherWay ? 0x83FF : 0x3FF);
					// The same throw says whether it may pull out
					var car = new Car { Lot = l, Road = lot.Road, Leaves = lot.Road > 0 && lot.Road < _data.Roads.Length && (askew & 0x8000) == 0, Parked = true, Type = type < 0 ? Draw( mix ) : type, At = at, Yaw = Wrap( heading / Units ), Height = float.NaN };
					car.Kind = _data.Kinds[car.Type];
					if ( Settle( car ) == -1 ) continue;
					Add( car );
					Dress( car );
				}
			_lots[l] = there;
		}
	}

	/// <summary>
	/// Now and then a parked car pulls out, those beside a road as well as those of some car parks (FUN_004CD3C0): it blinks
	/// for two seconds, waits for the road to be clear, and makes for it as if changing lanes.
	/// </summary>
	void Leave( Car car, Vector3 from )
	{
		var road = _data.Roads[car.Road];
		if ( car.Lane == 0 )
		{
			// Only as near as there are any in the game
			if ( (Random() & 0x3FF) != 0 || _onRoads >= Most || car.At.DistanceSquared( from ) >= GameRadius * GameRadius ) return;
			if ( car.Knock is null ) _gaps.Add( new( car.Lot, car.Road, car.Point, car.Type, car.At, car.Yaw, car.Up, car.State, car.Brake ) );
			car.State = road.BesideOther ? State.LaneRight : State.LaneLeft;
			car.Lane = 270;
			return;
		}
		if ( car.Lane > 150 ) { car.Lane--; return; }
		int point = Nearest( road, car.At ), behind = Math.Max( point - 2, 0 );
		if ( _taken[car.Road][behind] || Ahead( car.Road, behind, 8, false ) != 0 ) return;
		if ( car.Lot >= 0 ) _onRoads++;
		car.Lot = -1;
		car.Parked = car.Leaves = false;
		car.Point = point;
		car.Brake = 0;
		car.Target = Place( Along( car.Road, point + 3, false ) );
		car.Height = Conv.Position( car.At ).z;
		(car.WasAt, car.WasYaw) = (car.At, car.Yaw);
		_taken[car.Road][point] = true;
	}

	static int Nearest( Traffic.Road road, Vector3 at )
	{
		int best = 0;
		for ( int i = 1; i < road.Points.Length; i++ )
			if ( road.Points[i].DistanceSquared( at ) < road.Points[best].DistanceSquared( at ) ) best = i;
		return best;
	}

	/// <summary>
	/// The game fills its car parks and roadsides anew whenever one comes back to them. Here they stay, so a place that a car has
	/// left is taken again once one has gone as far as that, and isn't looking.
	/// </summary>
	void Refill( Vector3 from )
	{
		for ( int i = _gaps.Count - 1; i >= 0; i-- )
		{
			var gap = _gaps[i];
			float far = gap.At.Distance( from );
			if ( gap.Lot >= 0 ? !_lots[gap.Lot] : far > _radius + Leeway ) { _gaps.RemoveAt( i ); continue; }
			if ( far < GameRadius + Leeway || Seen( gap.At, from ) ) continue;
			_gaps.RemoveAt( i );
			// It may still be on its way out
			if ( _cars.Any( c => c.At.DistanceSquared( gap.At ) < 20 * 20 ) ) continue;
			var car = new Car { Lot = gap.Lot, Road = gap.Road, Point = gap.Point, Type = gap.Type, Kind = _data.Kinds[gap.Type], At = gap.At, Yaw = gap.Yaw, Up = gap.Up, State = gap.State, Brake = gap.Brake, Parked = true, Leaves = true, Height = float.NaN };
			Add( car );
		}
	}

	/// <summary>
	/// What's heard of a car (FUN_004CC0E0, FUN_004CCC30): its horn when it has stood for two seconds, at a red light too, and
	/// every two or so from then on; and a rush of air when its middle comes within 45 units of whoever drives there. In the
	/// game that's the taxi; here someone on foot hears it of a car that's moving.
	/// </summary>
	void Sounds( Car car, Vector3 from )
	{
		if ( Scene.IsEditor || car.At.DistanceSquared( from ) >= Effects.Usual * Effects.Usual ) return;
		if ( !car.Parked )
		{
			if ( !car.Stopping ) car.Waited = 0;
			else if ( car.Waited++ == 0x78 ) Effects.Play( Scene, _data.Horns[car.Id & 3], Conv.Position( car.At ) );
			else if ( (Random() & 15) + 0xF0 < car.Waited ) car.Waited = 0x78;
		}
		const float Close = 45;
		bool passing = _onFoot && car.Speed > 0.6944444f && from.DistanceSquared( car.At ) < Close * Close;
		foreach ( var (at, _) in _drivers ) passing |= at.DistanceSquared( car.At ) < Close * Close;
		if ( passing && !car.Passing ) Effects.Play( Scene, _data.Passes[car.Id & 1], Conv.Position( car.At ) );
		car.Passing = passing;
	}

	/// <summary>Something has run into a car: one of the game's sounds by how hard, and not again within five ticks (FUN_004CCC30). Taps too light for its second sound are quieter, which the game doesn't do.</summary>
	void Crash( Car car, Sandbox.Collision hit )
	{
		float speed = MathF.Abs( hit.Contact.NormalSpeed ) / Conv.Scale * TickLength * _data.Give;
		if ( speed <= 0.05f ) return;
		// No rush of air after that
		car.Passing = true;
		if ( _ticks >= _crashed ) Effects.Play( Scene, _data.Crashes[Math.Min( (int)(speed * 1.5f), 6 )], hit.Contact.Point, volume: MathF.Min( speed * 1.5f, 1 ) );
		_crashed = _ticks + 5;
	}

	/// <summary>Puts a parked car on the ground; what that's made of.</summary>
	int Settle( Car car )
	{
		var (height, surface, up) = _ground.Under( car.At, Above );
		if ( surface == -1 ) return -1;
		car.At = car.At.WithY( height );
		car.Up = Conv.Direction( up );
		return surface;
	}

	void TakeBehind( Car car, int count )
	{
		int road = car.Road, point = car.Point;
		for ( int i = 0; i < count; i++ )
		{
			if ( --point < 0 ) { road = _data.Roads[road].Before; point = _taken[road].Length - 1; }
			_taken[road][point] = true;
		}
	}

	/// <summary>
	/// The lights (FUN_00523C20): each crossing lets one direction go for ten seconds, the last three red for both. Red is a
	/// place on the road that counts as taken.
	/// </summary>
	void Lights()
	{
		for ( int i = 0; i < _data.Lights.Count; i++ )
		{
			if ( _lightTime[i] < 0 ) { _lightSide[i] ^= 1; _lightTime[i] = 600; }
			bool red = _lightTime[i] < 0xB4;
			for ( int side = 0; side < 2; side++ )
				if ( red || side != _lightSide[i] )
					foreach ( var (road, point) in _data.Lights[i][side] )
						if ( point >= 0 && point < _taken[road].Length ) _taken[road][point] = true;
			_lightTime[i]--;
		}
	}

	// --- Putting cars on the roads (FUN_004A9B80, FUN_004A9A10) ------------------------------------------------------

	/// <summary>How many points apart cars are put on a road.</summary>
	int Spacing( Traffic.Road road )
	{
		int spacing = road.Spacing > 8 ? Math.Max( road.Spacing - Busy, 8 ) : road.Spacing;
		return (road.Header & 0x1000) != 0 ? spacing * 2 : spacing;
	}

	/// <summary>
	/// In the game a car is gone once it's 1100 units off, so what comes to a light is only what was put on the roads around.
	/// Here they live on, and all end up on the same few roads. So each road's far part, one road a tick, is held at
	/// the number the game would put there: the furthest car goes when there are too many, and one comes, as far off, for too few.
	/// </summary>
	void Even( Vector3 from )
	{
		if ( _radius <= GameRadius || _data.End <= _data.First ) return;
		int r = _data.First + _ticks % (_data.End - _data.First), points = 0, furthest = -1;
		var road = _data.Roads[r];
		float most = 0;
		for ( int i = 0; i < road.Points.Length; i++ )
		{
			float far = road.Points[i].Distance( from );
			if ( far < GameRadius || far >= _radius ) continue;
			points++;
			if ( far > most && !Seen( road.Points[i], from ) ) (most, furthest) = (far, i);
		}
		if ( points == 0 ) return;
		int spacing = Math.Max( Spacing( road ), 1 ), count = 0;
		Car last = null;
		foreach ( var car in _cars )
		{
			if ( car.Parked || car.Road != r || car.At.Distance( from ) is var far && far < GameRadius ) continue;
			count++;
			if ( (last is null || far > last.At.Distance( from )) && !Seen( car.At, from ) ) last = car;
		}
		float right = (float)points / spacing;
		if ( count > right + 1 && last is not null )
		{
			Remove( last );
			_cars.Remove( last );
		}
		else if ( count < right - 1 && furthest >= 0 )
		{
			int gap = spacing, group = 0;
			Put( r, furthest, true, false, spacing, ref gap, false, ref group, from );
		}
	}

	/// <summary>
	/// Whether a car that comes into the game's range is one too many. The game lets one in at its edge when the
	/// road ahead is free for as far as cars are apart there (FUN_004A9A10).
	/// </summary>
	bool Turned( Car car, Vector3 from )
	{
		if ( car.Parked || _radius <= GameRadius ) return false;
		bool was = car.Away;
		float far = car.At.Distance( from );
		car.Away = far >= GameRadius;
		if ( was && !car.Away ) car.Extra = true;
		if ( !car.Extra ) return false;
		// By the time one looks away there may be room for it
		if ( Ahead( car.Road, car.Point, Spacing( _data.Roads[car.Road] ), (car.State & State.Fork) != 0 ) == 0 ) { car.Extra = false; return false; }
		return far > Gap && !Seen( car.At, from );
	}

	/// <summary>Whether something there may be on the screen: within 66 degrees of where one looks, so for any field of view there is.</summary>
	bool Seen( Vector3 at, Vector3 from ) => Vector3.Dot( (at - from).Normal, _look ) > 0.4f;

	/// <summary>Something else may have done away with one: a big enough bomb does with all that's near.</summary>
	void Lost()
	{
		for ( int i = _cars.Count - 1; i >= 0; i-- )
		{
			var car = _cars[i];
			if ( car.Body.IsValid() && (car.Trailer is null || car.Trailer.IsValid()) ) continue;
			Remove( car );
			_cars.RemoveAt( i );
		}
	}

	void Remove( Car car )
	{
		if ( car.Body.IsValid() ) car.Body.Destroy();
		if ( car.Trailer.IsValid() ) car.Trailer.Destroy();
		if ( car.Lot < 0 ) _onRoads--;
	}

	/// <summary>Every fifteen points of a road is a stretch. One that has just come near is filled from its far end.</summary>
	void Fill( Vector3 from )
	{
		(_near, _wasNear) = (_wasNear, _near);
		for ( int r = _data.First; r < _data.End; r++ )
		{
			var points = _data.Roads[r].Points;
			var near = _near[r];
			near[0] = near[1] = near[2] = 0;
			for ( int b = 0; b < 96 && b * 15 < points.Length; b++ )
				if ( points[b * 15].DistanceSquared( from ) < _radius * _radius ) near[b >> 5] |= 1u << (b & 31);
		}
		for ( int r = _data.First; r < _data.End; r++ )
		{
			var road = _data.Roads[r];
			int n = road.Points.Length;
			int spacing = Spacing( road );
			for ( int b = 0; b < 96 && b * 15 < n; b++ )
			{
				if ( !Has( _near[r], b ) ) continue;
				bool before = b > 0 ? Has( _near[r], b - 1 ) : Has( _near[road.Before], Math.Min( (_data.Roads[road.Before].Points.Length - 1) / 15, 95 ) );
				int first = b * 15, group = 0, gap = spacing;
				if ( Has( _wasNear[r], b ) )
				{
					// Where the road comes into range cars keep driving in
					if ( !before || _radius > GameRadius && Edge( r, b, from ) ) Put( r, first, true, false, spacing, ref gap, false, ref group, from );
					continue;
				}
				// One time in sixteen a few in a bunch
				if ( (Random() & 15) == 0 ) { group = (int)(Random() % 3); gap = 3; }
				bool odd = (Random() & 1) != 0;
				// With the stretch before it near as well it's the points up to this one's start that are filled
				for ( int i = before ? Math.Min( 14, first - 1 ) : Math.Min( 14, n - 1 - first ); i >= 0; i-- )
				{
					int point = before ? first - i : first + i;
					if ( point >= n - gap || Put( r, point, !before, true, spacing, ref gap, odd, ref group, from ) ) i -= gap;
				}
			}
		}
	}

	/// <summary>Whether a road comes into the game's range at this stretch: cars are let in there as in the game.</summary>
	bool Edge( int r, int b, Vector3 from )
	{
		var points = _data.Roads[r].Points;
		if ( points[b * 15].DistanceSquared( from ) >= GameRadius * GameRadius || Seen( points[b * 15], from ) ) return false;
		var before = b > 0 ? points[(b - 1) * 15] : _data.Roads[_data.Roads[r].Before].Points is { Length: > 0 } last ? last[(last.Length - 1) / 15 * 15] : points[0];
		return before.DistanceSquared( from ) >= GameRadius * GameRadius;
	}

	static bool Has( uint[] near, int b ) => (near[b >> 5] >> (b & 31) & 1) != 0;

	bool Put( int r, int point, bool ahead, bool park, int spacing, ref int gap, bool odd, ref int group, Vector3 from )
	{
		if ( _onRoads >= Most ) return false;
		var road = _data.Roads[r];
		int type = Draw( road.Mix );
		if ( type > 9 ) gap += 6;
		if ( ahead ? BusyAhead( r, Math.Max( point - 10, 0 ), 10 + gap ) : BusyBehind( r, Math.Min( point + 10, road.Points.Length - 1 ), 10 + gap ) ) return false;
		if ( road.Points[point].Distance( from ) < Gap ) return false;
		if ( group == 0 ) gap = spacing; else group--;
		if ( group == 0 || !odd ) Create( type, r, point );
		if ( park && (group == 0 || odd) && point > 4 && (road.Header & 0x2000) != 0 && (_made & 0x18) != 0 && _onRoads < Most ) Park( Draw( 1 ), r, point );
		return true;
	}

	int Draw( int mix )
	{
		uint draw = Random();
		var (first, count) = _data.Mixes[mix, draw & 7];
		return first + (int)(draw >> 4) % Math.Max( count, 1 );
	}

	bool BusyAhead( int road, int point, int count ) => _taken[road][point] || Ahead( road, point, count, false ) != 0;

	/// <summary>Is anything on the road here or in the points before (FUN_004A8AA0)?</summary>
	bool BusyBehind( int road, int point, int count )
	{
		for ( int i = 0; i <= count; i++ )
		{
			if ( _taken[road][point] ) return true;
			if ( --point >= 0 ) continue;
			road = _data.Roads[road].Before;
			if ( road >= _taken.Length ) return false;
			point = _taken[road].Length - 1;
		}
		return false;
	}

	/// <summary>How many points ahead the road is taken, or 0 when it's free that far.</summary>
	int Ahead( int road, int point, int count, bool fork )
	{
		for ( int i = 1; i <= count; i++ )
		{
			if ( ++point >= _taken[road].Length ) { road = Next( road, fork ); point = 0; }
			if ( _taken[road][point] ) return i;
		}
		return 0;
	}

	int Next( int road, bool fork )
	{
		var r = _data.Roads[road];
		int next = fork ? r.Fork : r.Forward;
		if ( next == 0 ) next = fork ? r.Forward : r.Fork;
		return next < _data.Roads.Length ? next : road;
	}

	(int Road, int Point) Along( int road, int point, bool fork )
	{
		for ( int i = 0; i < 16 && point >= _taken[road].Length; i++ )
		{
			point -= _taken[road].Length;
			road = Next( road, fork );
		}
		return (road, Math.Min( point, _taken[road].Length - 1 ));
	}

	Vector3 Place( (int Road, int Point) at ) => _data.Roads[at.Road].Points[at.Point];

	/// <summary>How many there have been.</summary>
	int _made;

	Car Make( int type, int road, int point, bool rival )
	{
		_made++;
		var kind = _data.Kinds[type];
		var car = new Car { Type = type, Kind = kind, Rival = rival, Road = road, Point = point, At = _data.Roads[road].Points[point] };
		car.Target = Place( Along( road, point + 3, false ) );
		var way = car.Target - car.At;
		car.Yaw = MathF.Atan2( way.x, way.z );
		car.Height = float.NaN;
		return car;
	}

	void Add( Car car )
	{
		car.WasAt = car.At;
		car.WasYaw = car.Yaw;
		car.Turn = _made;
		car.Id = _ids++;
		car.Body = Build( car.Kind, car, false );
		_cars.Add( car );
		if ( car.Lot < 0 ) _onRoads++;
	}

	/// <summary>The bus's adverts and the truck's trailer.</summary>
	void Dress( Car car )
	{
		if ( car.Type == 10 ) Part( car.Body, _data.Adverts[Random() & 3], Vector3.Zero );
		if ( car.Type != 11 ) return;
		car.Trailer = Build( _data.Kinds[12 + (Random() & 1)], car, true );
		car.TrailerYaw = car.WasTrailerYaw = car.Yaw;
	}

	void Create( int type, int road, int point )
	{
		// One in sixteen is a taxi (FUN_004CD1D0)
		bool rival = (Random() & 15) == 0;
		var car = Make( rival ? 0 : type, road, point, rival );
		car.Speed = _data.Roads[road].Speed * 0.7f;
		Add( car );
		Dress( car );
		_taken[road][point] = true;
	}

	/// <summary>
	/// A car parked beside the road, 50 units over, nose in; one in four, and anything big, stands along it with its hazard
	/// lights on (FUN_004CDE40).
	/// </summary>
	void Park( int type, int road, int point )
	{
		var car = Make( type, road, point, false );
		car.At += new Vector3( MathF.Cos( car.Yaw ), 0, -MathF.Sin( car.Yaw ) ) * -50;
		if ( Settle( car ) is -1 or 0xC ) return;
		car.Parked = car.Leaves = true;
		car.Brake = 1;
		if ( (Random() & 3) == 0 || type > 7 ) car.State = State.LaneLeft | State.LaneRight;
		else car.Yaw += MathF.PI / 4;
		Add( car );
	}

	GameObject Build( Traffic.Kind kind, Car car, bool trailer )
	{
		using var scope = Scene.Push();
		var go = new GameObject( GameObject, true, $"traffic_{kind.Body:X8}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		var body = go.AddComponent<ModelRenderer>();
		body.Model = _mount.LoadAt( kind.Body, Stage );
		if ( kind.Paints is not null ) body.Tint = kind.Paints[Random() & 31];
		// Solid once it's near
		var solid = go.AddComponent<ModelCollider>( false );
		solid.Model = body.Model;
		CrazyTaxiShadowVolume shadow = null;
		if ( kind.Shadow != 0 )
		{
			// Apart from the car: it stays flat on the ground when that goes over
			var on = new GameObject( go, true, "shadow" );
			on.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
			shadow = on.AddComponent<CrazyTaxiShadowVolume>();
			shadow.Model = _mount.VolumeAt( kind.Shadow, Stage );
			shadow.Seen = false;
		}
		solid.Surface = Surface.FindByName( "metal.sheet" );
		solid.Friction = 0.8f;
		var bumper = go.AddComponent<CrazyTaxiBumper>();
		bumper.Hit = ( hit, first ) => Struck( car, trailer, hit, first );
		bumper.Hurt = damage => Blown( car, trailer, damage );
		car.Bodies.Add( (solid, shadow) );
		if ( kind.Extra != 0 ) Part( go, kind.Extra, Vector3.Zero );
		foreach ( var wheel in kind.Wheels ) car.Wheels.Add( (Part( go, wheel.Model, wheel.At ).GameObject, trailer) );
		if ( kind.Left[0] != 0 ) car.Lamps.Add( (Part( go, 0, Vector3.Zero ), Part( go, 0, Vector3.Zero ), kind) );
		return go;
	}

	ModelRenderer Part( GameObject on, uint model, Vector3 at )
	{
		var go = new GameObject( on, true, "part" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		go.LocalPosition = Conv.Position( at );
		var renderer = go.AddComponent<ModelRenderer>( model != 0 );
		if ( model != 0 ) renderer.Model = _mount.LoadAt( model, Stage );
		return renderer;
	}

	// --- Driving (FUN_004CC0E0) --------------------------------------------------------------------------------------

	const float Units = 65536 / (2 * MathF.PI);

	void Drive( Car car )
	{
		car.WasAt = car.At;
		car.WasYaw = car.Yaw;
		car.WasTrailerYaw = car.TrailerYaw;

		Choose( car );
		var knock = car.Knock;
		bool fork = (car.State & State.Fork) != 0;
		if ( (car.State & State.Chosen) == 0 ) ChangeLane( car );

		// The nearest point, on from the last
		for ( int i = 0; i < 8; i++ )
		{
			var on = Along( car.Road, car.Point + 1, fork );
			if ( Place( on ).DistanceSquared( car.At ) >= _data.Roads[car.Road].Points[car.Point].DistanceSquared( car.At ) ) break;
			(car.Road, car.Point) = on;
		}

		// It aims three points ahead, and further to begin with as it changes lanes
		bool lanes = (car.State & (State.LaneLeft | State.LaneRight)) != 0;
		int look = lanes && car.Lane < 150 ? (car.Lane >> 4) + 3 : 3;
		car.Target = car.Target * 0.6f + Place( Along( car.Road, car.Point + look, fork ) ) * 0.4f;

		// Which way that is from the way it faces, and the wheels turned towards it: at most 0x1400, by 0x40 a tick
		var way = car.Target - car.At;
		float off = Wrap( MathF.Atan2( way.x, way.z ) - car.Yaw ) * Units;
		car.Steer += (((off * 0.6f).Clamp( -0x1400, 0x1400 ) - car.Steer) * 0.4f).Clamp( -0x40, 0x40 );

		if ( knock is { Halt: > 0 } )
		{
			knock.Halt--;
			car.Throttle = car.Brake = 0;
			car.Stopping = false;
			if ( car.Speed < 0.05f ) car.Still++;
			Slide( car );
			Trail( car );
			return;
		}

		// How careful to be: 6 back up, 4 stop, 3 crawl, 2 and 1 slow for a bend
		int care = 0;
		int ahead = Ahead( car.Road, car.Point, car.Type >= 10 ? 9 : 7, fork );
		// One that has stood for minutes squeezes in. The game's lights can hold a bus for good, when there's always someone in
		// the four points past its own; there nobody stays around for that long
		int stop = car.Still >= Stuck ? 2 : car.Type >= 10 ? 4 : 3;
		if ( ahead > 0 ) care = ahead <= stop ? 4 : 3;
		if ( care == 0 && knock is not null && BacksUp( car ) ) care = 6;
		if ( care == 0 )
		{
			float turn = MathF.Abs( off );
			if ( turn > 0x1000 ) care = 3;
			else if ( turn > 0xD00 ) care = 2;
			else if ( turn > 0xA00 ) care = 1;
			else
			{
				var beyond = Place( Along( car.Road, car.Point + 8, fork ) ) - car.Target;
				float straight = MathF.Abs( Vector3.Dot( beyond.WithY( 0 ).Normal, way.WithY( 0 ).Normal ) );
				care = straight < 0.9f ? 2 : straight < 0.95f ? 1 : 0;
			}
		}
		if ( knock is not null && care is > 1 and < 5 ) knock.Patience = 0;
		float want = _data.Roads[car.Road].Speed;
		if ( care == 1 ) want = MathF.Min( want, 2.0833333f );
		if ( care == 2 ) want = MathF.Min( want, 1.3888889f );
		if ( care == 3 ) want = 0.6944444f;
		if ( care == 4 ) want = 0;
		if ( care == 6 ) want = -0.6944444f;
		if ( car.Rival )
		{
			if ( care == 0 ) want = MathF.Max( want * 1.3f, 4.6296296f );
			else if ( care < 3 ) want *= 2.5f;
		}

		car.Stopping = want == 0;

		// Throttle and brakes, as every vehicle of the game's (see Movers)
		float share = 1000 / car.Kind.Mass * 0.01f + 0.06f, over = car.Speed - want;
		car.Brake = 0;
		if ( want == 0 ) { car.Throttle = 0; car.Brake = MathF.Abs( over ) > 1.3888889f ? 2 * share : share; }
		else if ( want < 0 ) car.Throttle = MathF.Abs( over ) > 0.6944445f ? 0 : car.Throttle - 0.001f;
		else if ( over < 0 ) { if ( car.Throttle < 2 * share ) car.Throttle += 0.001f; }
		else if ( over < 0.6944444f ) car.Throttle *= 0.5f;
		else { car.Throttle = 0; if ( over > 1.3888889f ) car.Brake = share / 2; }
		if ( car.Throttle > 2 * share ) car.Throttle = share;
		if ( knock is null ) car.Speed = MathF.Max( car.Speed + car.Throttle - car.Brake, 0 ) * (1 - 0.015f) * 0.9998f;
		// Stuck until it has got away, not just begun to
		if ( car.Speed < 0.05f ) car.Still++;
		else if ( car.Still < Stuck || ahead == 0 ) car.Still = 0;

		if ( knock is not null )
		{
			Slide( car );
			Trail( car );
			return;
		}
		car.Yaw += car.Speed * MathF.Tan( car.Steer / Units ) / car.Kind.Wheelbase;
		car.At += new Vector3( MathF.Sin( car.Yaw ), 0, MathF.Cos( car.Yaw ) ) * car.Speed;
		car.At.y = _data.Roads[car.Road].Points[car.Point].y;
		car.Rolled += car.Speed * 0.2f;
		Trail( car );
	}

	void Trail( Car car )
	{
		if ( car.Trailer is not null )
		{
			// It trails after its hitch (FUN_00508330)
			var hitch = Hitch( car.At, car.Yaw );
			var wasHitch = Hitch( car.WasAt, car.WasYaw );
			var behind = wasHitch - Forward( car.WasTrailerYaw ) * TrailerLength;
			var line = hitch - behind;
			car.TrailerYaw = car.Yaw + Wrap( MathF.Atan2( line.x, line.z ) - car.Yaw ).Clamp( -Fold, Fold );
		}
	}

	/// <summary>Where a truck's trailer is hitched, how far behind that it is, and how sharply they fold (0x005A0D50, 0x0059FA70, 0x005A1000).</summary>
	const float HitchBehind = 32, TrailerLength = 100, Fold = 0x3000 / Units;

	static Vector3 Forward( float yaw ) => new( MathF.Sin( yaw ), 0, MathF.Cos( yaw ) );
	static Vector3 Hitch( Vector3 at, float yaw ) => at - Forward( yaw ) * HitchBehind;

	static float Wrap( float a ) => a - 2 * MathF.PI * MathF.Round( a / (2 * MathF.PI) );

	/// <summary>Near the end of its road a car picks where to go on, and shows it (FUN_004CB6B0).</summary>
	void Choose( Car car )
	{
		var road = _data.Roads[car.Road];
		if ( car.Point > 0 && car.Point < Math.Max( road.Points.Length - 14, 2 ) )
		{
			car.State &= ~(State.Chosen | State.Fork | State.TurnLeft | State.TurnRight);
			return;
		}
		if ( (car.State & State.Chosen) != 0 ) return;
		car.State = State.Chosen;
		if ( road.Fork != 0 && (Random() & 1) != 0 ) car.State |= State.Fork;
		int turns = road.Turns( (car.State & State.Fork) != 0 );
		if ( turns == 1 ) car.State |= State.TurnLeft;
		if ( turns == 2 ) car.State |= State.TurnRight;
	}

	/// <summary>
	/// Now and then a car goes over to the lane beside, if there's room (FUN_004CBDF0): it blinks for two seconds, then
	/// makes for the other road.
	/// </summary>
	void ChangeLane( Car car )
	{
		var road = _data.Roads[car.Road];
		if ( (car.State & (State.LaneLeft | State.LaneRight)) == 0 )
		{
			if ( road.Beside == 0 || road.Beside >= _data.Roads.Length ) return;
			if ( !car.Rival && (Random() & 0x3FF) != 0 || car.Rival && Ahead( car.Road, car.Point, 7, false ) == 0 ) return;
			if ( Beside( car, road ) < 0 ) return;
			car.State |= road.BesideOther ? State.LaneRight : State.LaneLeft;
			car.Lane = car.Rival ? 360 : 450;
			return;
		}
		if ( car.Lane > 0 ) car.Lane--;
		if ( car.Lane == 150 ) car.Lane = 0;
		else if ( car.Lane is > 150 and < 330 && road.Beside != 0 && road.Beside < _data.Roads.Length && Beside( car, road ) is >= 0 and var point )
		{
			car.Road = road.Beside;
			car.Point = point;
			car.Lane = 149;
		}
		if ( car.Lane == 0 ) car.State &= ~(State.LaneLeft | State.LaneRight);
	}

	/// <summary>The point of the lane beside that's level with a car, or -1 when it's too near an end or there's someone there.</summary>
	int Beside( Car car, Traffic.Road road )
	{
		if ( car.Point <= 23 || car.Point >= road.Points.Length - 23 ) return -1;
		var points = _data.Roads[road.Beside].Points;
		int best = 0;
		for ( int i = 1; i < points.Length; i++ )
			if ( points[i].DistanceSquared( car.At ) < points[best].DistanceSquared( car.At ) ) best = i;
		if ( best < 2 || _taken[road.Beside][best - 2] || Ahead( road.Beside, best - 2, 8, false ) != 0 ) return -1;
		return best;
	}

	// --- Showing them ------------------------------------------------------------------------------------------------

	void Show( Car car, float part, Vector3 from )
	{
		bool near = car.At.DistanceSquared( from ) < Near * Near;
		if ( car.Flight is not null ) { PutFlying( car, near ); return; }
		Put( car, part, near );
		// Only solid once it's in its place: a body that's moved there afterwards hits what's there as fast as it was far off
		foreach ( var (solid, shadow) in car.Bodies )
		{
			if ( solid.Enabled != near ) solid.Enabled = near;
			if ( shadow is null ) continue;
			shadow.Seen = near;
			if ( Garage && near ) shadow.Model = _mount.VolumeAt( car.Kind.Shadow, Stage, car.Up.z > 0.999f );
		}
	}

	void Put( Car car, float part, bool near )
	{
		if ( car.Knock is not null ) { PutKnocked( car, part ); return; }
		if ( car.Parked )
		{
			if ( !car.Stood )
			{
				car.Stood = true;
				Place( car.Body, Conv.Position( car.At ), car.Yaw, car.Up );
				if ( car.Trailer is not null )
				{
					var behind = Hitch( car.At, car.Yaw ) - Forward( car.Yaw ) * TrailerLength;
					var (height, surface, up) = _ground.Under( behind, Above );
					Place( car.Trailer, Conv.Position( surface == -1 ? behind : behind.WithY( height ) ), car.Yaw, surface == -1 ? car.Up : Conv.Direction( up ) );
				}
			}
			if ( car.State != 0 || car.Brake > 0 ) Lights( car );
			return;
		}
		// Far off the ground under it is only looked for now and then
		bool look = near || ((_frames + car.Turn) & 15) == 0;
		var at = Vector3.Lerp( car.WasAt, car.At, part );
		float yaw = car.WasYaw + (car.Yaw - car.WasYaw) * part;
		Stand( car.Body, at, yaw, look, ref car.Height, ref car.Lift, ref car.Up );
		if ( car.Trailer is not null )
		{
			float turned = car.WasTrailerYaw + Wrap( car.TrailerYaw - car.WasTrailerYaw ) * part;
			if ( float.IsNaN( car.TrailerHeight ) ) (car.TrailerHeight, car.TrailerLift, look) = (car.Height, car.Lift, true);
			Stand( car.Trailer, Hitch( at, yaw ) - Forward( turned ) * TrailerLength, turned, look, ref car.TrailerHeight, ref car.TrailerLift, ref car.TrailerUp );
		}
		if ( near )
		{
			// Forwards is the models' -X, so the wheels roll about Y
			var roll = Rotation.FromPitch( -(car.Rolled % (2 * MathF.PI)) * 180 / MathF.PI );
			foreach ( var (wheel, _) in car.Wheels ) wheel.LocalRotation = roll;
		}
		Lights( car );
	}

	/// <summary>Its blinkers and brake lights.</summary>
	void Lights( Car car )
	{
		if ( car.Lamps.Count == 0 ) return;
		bool lit = (_ticks & 16) != 0;
		int left = lit && (car.State & (State.TurnLeft | State.LaneLeft)) != 0 ? 1 : 0;
		int right = lit && (car.State & (State.TurnRight | State.LaneRight)) != 0 ? 1 : 0;
		int brake = car.Brake > 0 ? 2 : 0;
		foreach ( var (l, r, kind) in car.Lamps )
		{
			Lamp( l, kind.Left, left + brake );
			Lamp( r, kind.Right, right + brake );
		}
	}

	void Lamp( ModelRenderer on, uint[] models, int which )
	{
		uint model = which == 0 ? 0 : models[which - 1];
		if ( model != 0 && _mount.LoadAt( model, Stage ) is var lit && on.Model != lit ) on.Model = lit;
		if ( on.Enabled != (model != 0) ) on.Enabled = model != 0;
	}

	float? Ground( Vector3 p, out Vector3 normal )
	{
		var hit = Scene.Trace.Ray( p + Vector3.Up * 8 * Conv.Scale, p - Vector3.Up * 16 * Conv.Scale ).WithTag( "crazytaxi_ground" ).Run();
		normal = hit.Normal;
		return hit.Hit ? hit.HitPosition.z : null;
	}

	/// <summary>Stands a vehicle on the ground under it, tilted as the ground is.</summary>
	void Stand( GameObject go, Vector3 at, float yaw, bool look, ref float height, ref float lift, ref Vector3 up )
	{
		var p = Conv.Position( at );
		bool first = float.IsNaN( height );
		if ( !first && !look ) height = p.z + lift;
		else if ( Ground( p.WithZ( first ? p.z : height ), out var normal ) is { } ground )
		{
			height = ground;
			up = first ? normal : Vector3.Lerp( up, normal, (Time.Delta * 10).Clamp( 0, 1 ) ).Normal;
		}
		else height = p.z - 5 * Conv.Scale;
		lift = height - p.z;
		Place( go, p.WithZ( height ), yaw, up );
	}

	static void Place( GameObject go, Vector3 at, float yaw, Vector3 up )
	{
		var facing = Conv.Direction( Forward( yaw ) );
		facing = (facing - up * Vector3.Dot( facing, up )).Normal;
		go.WorldTransform = new Transform( at, Rotation.LookAt( -facing, up ) );
	}
}

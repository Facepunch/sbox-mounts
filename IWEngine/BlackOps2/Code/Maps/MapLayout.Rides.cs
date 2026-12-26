using BlackOps2.Formats;

namespace BlackOps2;

// Lifts, a cable car, a bus and a tank
sealed partial class MapLayout
{
	public RidePlan[] Rides { get; private init; } = [];

	/// <summary>How fast lifts go, and what share of the time they take to get there and to slow down.</summary>
	const float LiftSpeed = 100, LiftEase = 0.25f;
	const float PodTime = 3, PodEase = 0.033f, GondolaTime = 10, GondolaEase = 0.1f;
	/// <summary>One of two lifts waits between two floors, so that people can only get on its roof.</summary>
	const float StuckOffset = -1264;
	const string GondolaName = "zipline_gondola", BusName = "the_bus", TankName = "tank";
	/// <summary>Distances between points of a road, and how well vehicles speed up and brake, in inches.</summary>
	const float RoadStep = 16, BusPull = 60, BusBrake = 110, TankPull = 100, TankBrake = 100, BusWheels = 250, TankWheels = 120, TankSpeed = 8 * Mph, LeastSpeed = 12;

	/// <summary>How far along something is that starts and stops gently.</summary>
	static float Ease( float time, float share )
	{
		float top = 1 / (1 - share);
		return time < share ? top * time * time / (2 * share) : time > 1 - share ? 1 - top * (1 - time) * (1 - time) / (2 * share) : top * (time - share / 2);
	}

	static RideLeg Straight( Transform from, Transform to, float time, float ease, int next )
	{
		int count = Math.Max( 1, (int)MathF.Ceiling( time / RideLeg.Step ) );
		return new( Enumerable.Range( 0, count + 1 ).Select( x => Transform.Lerp( from, to, Ease( x / (float)count, ease ), true ) ).ToArray(), next );
	}

	static IEnumerable<RidePlan> FindRides( MapKind kind, ZoneAssets assets, ILookup<string, Dictionary<string, string>> named )
	{
		foreach ( var id in new[] { "1b", "1c", "1d", "3", "3b", "3c", "3d" } )
		{
			if ( named[$"{LiftPart}bldg{id}_body"].FirstOrDefault() is not { } body ) continue;
			var stops = new SortedDictionary<int, Transform>();
			for ( var stop = body; stop is not null && stops.TryAdd( Get( stop, "script_location" ).ToInt(), Place( stop ) ); stop = named[Get( stop, "target" )].FirstOrDefault() ) { }
			var places = stops.Values.ToList();
			if ( places.Count < 2 ) continue;
			// They go down floor by floor, and up again with one stop on the way
			if ( id != "3c" && places.Count > 2 ) places.Add( places[1] );
			int count = places.Count;
			var next = Enumerable.Range( 0, count ).Select( x => (x + 1) % count ).ToList();
			int[] firsts = id switch { "1c" or "3d" => [1], "3c" => [3], "3" => [count, 2], "3b" => [2, count], _ => [0] };
			if ( firsts.Contains( count ) )
			{
				places.Add( places[1].WithPosition( places[1].Position + Vector3.Up * StuckOffset ) );
				next.Add( 2 );
			}
			yield return new( $"lift {id}", RideKind.Lift, body["model"], places.Select( ( x, i ) => Straight( x, places[next[i]], x.Position.Distance( places[next[i]].Position ) / LiftSpeed, LiftEase, next[i] ) ).ToArray(), firsts ) { Home = Place( body ) };
		}

		if ( named[$"{LiftPart}bldg1a_body"].FirstOrDefault() is { } pod && named[Get( pod, "target" )].FirstOrDefault() is { } ground )
			yield return new( "pod", RideKind.Pod, pod["model"], [Straight( Place( pod ), Place( ground ), PodTime, PodEase, 1 ), Straight( Place( ground ), Place( pod ), PodTime, PodEase, 0 )], [0] ) { Home = Place( pod ) };

		if ( named[GondolaName].FirstOrDefault() is { } gondola && named["gondola_struct_roof"].FirstOrDefault() is { } roof && named["gondola_struct_docks"].FirstOrDefault() is { } docks )
		{
			var home = Place( gondola );
			int StopOf( string name ) => name.StartsWith( "roof" ) ? 0 : 1;
			RideDoor DoorOf( Dictionary<string, string> door, float way )
			{
				string place = Get( door, "script_noteworthy" );
				bool stays = Get( door, "targetname" ).Contains( "landing" );
				float side = (StopOf( place ) == 0 ? 1 : -1) * (place.EndsWith( "left" ) ? 1 : -1);
				return new( door["model"], stays ? Place( door ) : home.ToLocal( Place( door ) ), Vector3.Forward * way * side, StopOf( place ), stays );
			}
			yield return new( "gondola", RideKind.Gondola, gondola["model"], [Straight( Place( roof ), Place( docks ), GondolaTime, GondolaEase, 1 ), Straight( Place( docks ), Place( roof ), GondolaTime, GondolaEase, 0 )], [0] )
			{
				Home = home,
				Doors = [.. named["gondola_doors"].Concat( named["gondola_landing_doors"] ).Select( x => DoorOf( x, 24 ) ), .. named["gondola_gates"].Concat( named["gondola_landing_gates"] ).Select( x => DoorOf( x, 46.5f ) )],
				Counters = [.. named["gondola_move_trigger"].Select( x => new RideCounter( Point( x ), false, StopOf( Get( x, "script_string" ) ), 750, StopOf( Get( x, "script_string" ) ) == 0 ? "ride to the docks" : "ride to the roof" ) ),
					.. named["gondola_call_trigger"].Select( x => new RideCounter( Point( x ), false, 1 - StopOf( Get( x, "script_string" ) ), 0, "call the gondola" ) )]
			};
		}

		if ( kind.Id == "zm_transit" && named[BusName].FirstOrDefault() is { } bus && FindRoad( named, "BUS_OPENING" ) is { } opening && FindRoad( named, "BUS_START" ) is { } round )
		{
			var home = Place( bus );
			string[] towns = ["depot", "diner", "farm", "power", "town"];
			var legs = new List<RideLeg> { opening.Leg( 0, opening.Length, 12 * Mph, BusPull, BusBrake, BusWheels, 1 ) };
			var at = towns.Select( x => round.PlaceOf( x ) ).ToArray();
			if ( at.All( x => x >= 0 ) )
			{
				for ( int i = 0; i < at.Length; i++ ) legs.Add( round.Leg( at[i], i + 1 < at.Length ? at[i + 1] : round.Length, 18 * Mph, BusPull, BusBrake, BusWheels, (i + 1) % at.Length + 1 ) );
				yield return new( "bus", RideKind.Bus, bus["model"], legs.ToArray(), [0] )
				{
					Home = home,
					Wheelbase = BusWheels,
					RoadHeight = 35,
					Blockers = named["bus_door_blocker"].Select( x => (home.ToLocal( Place( x ) ), BlocksOf( assets.Clip, x )) ).Where( x => x.Item2 is { Length: > 0 } ).ToArray()
				};
			}
		}

		if ( CanBuild( kind ) && FindPlane( named ) is { } plane ) yield return plane;

		if ( named[TankName].FirstOrDefault( x => Get( x, "classname" ) == "script_vehicle" ) is { } tank && FindRoad( named, "tank_start" ) is { } track && track.PlacesOf( "tank_stop" ) is [_, var half, ..] )
			yield return new( "tank", RideKind.Tank, tank["model"], [track.Leg( 0, half, TankSpeed, TankPull, TankBrake, TankWheels, 1, true ), track.Leg( half, track.Length, TankSpeed, TankPull, TankBrake, TankWheels, 0, true )], [0] )
			{
				Home = Place( tank ),
				Wheelbase = TankWheels,
				Counters = [new( new Vector3( 0, 0, 100 ), true, -1, 500, "drive the tank" ), .. named["trig_tank_station_call"].Select( x => new RideCounter( Point( x ), false, Get( x, "script_noteworthy" ).EndsWith( "village" ) ? 1 : 0, 500, "call the tank" ) )]
			};
	}

	const float PlaneSpeed = 40 * Mph, DiveSpeed = 80 * Mph, PlanePull = 160, PlaneNose = 150, NoBrake = 1e7f;
	static Vector3[] PlaneFall => [new( -1165, -3576, -4724 ), new( -1176, -3584, -7600 )];

	static RidePlan FindPlane( ILookup<string, Dictionary<string, string>> named )
	{
		if ( named["plane_craftable"].FirstOrDefault() is not { } plane || named["plane_fly_trigger"].FirstOrDefault() is not { } trigger || FindRoad( named, "zombie_plane_flight_path" ) is not { } start || FindRoad( named, "zombie_plane_bridge_approach", PlaneFall ) is not { } end ) return null;
		// It vanishes over the island and comes out of the clouds over the bridge
		return new( BuildKind.Plane, RideKind.Plane, plane["model"], [start.Leg( 0, start.Length, PlaneSpeed, PlanePull, NoBrake, PlaneNose, 1 ), end.Leg( 0, end.Length, DiveSpeed, NoBrake, NoBrake, PlaneNose, 0 )], [0] )
		{
			Home = Place( plane ),
			Counters = [new( Point( trigger ), false, 0, 0, "fly to the bridge" )]
		};
	}

	/// <summary>A road that vehicles follow, through all of its points.</summary>
	sealed class Road
	{
		public List<Vector3> Points { get; } = [];
		public List<float> Along { get; } = [];
		public List<(float At, float Speed)> Limits { get; } = [];
		public List<(float At, string Name)> Marks { get; } = [];
		public bool IsRound { get; init; }
		public float Length => Along[^1];

		public float PlaceOf( string name ) => Marks.Where( x => x.Name == name ).Select( x => x.At ).DefaultIfEmpty( -1 ).First();
		public float[] PlacesOf( string name ) => Marks.Where( x => x.Name == name ).Select( x => x.At ).ToArray();

		public Vector3 At( float way )
		{
			if ( IsRound ) way = (way % Length + Length) % Length;
			else if ( way >= Length ) return Points[^1] + (Points[^1] - Points[^2]).Normal * (way - Length);
			int next = Along.BinarySearch( way );
			next = Math.Clamp( next < 0 ? ~next : next, 1, Along.Count - 1 );
			return Vector3.Lerp( Points[next - 1], Points[next], (way - Along[next - 1]) / MathF.Max( Along[next] - Along[next - 1], 0.001f ) );
		}

		/// <param name="steady">It never goes slower or faster on its way.</param>
		public RideLeg Leg( float from, float to, float speed, float pull, float brake, float wheels, int next, bool steady = false )
		{
			int count = Math.Max( 2, (int)((to - from) / RoadStep) );
			float step = (to - from) / count;
			var speeds = new float[count + 1];
			for ( int i = 0; i <= count; i++ )
			{
				float way = from + i * step;
				speeds[i] = steady ? speed : Limits.Where( x => x.At <= way + 1 && x.At >= from - 1 ).Select( x => x.Speed ).DefaultIfEmpty( speed ).Last();
			}
			speeds[0] = speeds[count] = LeastSpeed;
			for ( int i = 1; i <= count; i++ ) speeds[i] = MathF.Min( speeds[i], MathF.Sqrt( speeds[i - 1] * speeds[i - 1] + 2 * pull * step ) );
			for ( int i = count - 1; i >= 0; i-- ) speeds[i] = MathF.Min( speeds[i], MathF.Sqrt( speeds[i + 1] * speeds[i + 1] + 2 * brake * step ) );
			var frames = new List<Transform>();
			float time = 0, due = 0;
			for ( int i = 0; i < count; i++ )
			{
				float takes = 2 * step / (speeds[i] + speeds[i + 1]);
				for ( ; due < time + takes; due += RideLeg.Step ) frames.Add( Stand( from + (i + (due - time) / takes) * step ) );
				time += takes;
			}
			frames.Add( Stand( to ) );
			return new( frames.ToArray(), next );

			Transform Stand( float way )
			{
				var back = At( way );
				return new( back, Rotation.LookAt( At( way + wheels ) - back ) );
			}
		}
	}

	static Road FindRoad( ILookup<string, Dictionary<string, string>> named, string start, params Vector3[] more )
	{
		Dictionary<string, string> Node( string name ) => named[name].FirstOrDefault( x => Get( x, "classname" ).StartsWith( "info_vehicle_node" ) );
		var nodes = new List<Dictionary<string, string>>();
		var node = Node( start );
		for ( ; node is not null && !nodes.Contains( node ) && nodes.Count < 1000; node = Node( Get( node, "target" ) ) ) nodes.Add( node );
		if ( nodes.Count < 3 ) return null;
		bool round = node is not null;
		nodes.AddRange( more.Select( x => new Dictionary<string, string> { ["origin"] = FormattableString.Invariant( $"{x.x} {x.y} {x.z}" ) } ) );
		// Its last point can be right where the first one is
		if ( round && Point( nodes[^1] ).Distance( Point( nodes[0] ) ) < RoadStep * 4 ) nodes.RemoveAt( nodes.Count - 1 );
		var points = nodes.Select( Point ).ToArray();
		int count = points.Length;
		Vector3 Of( int i ) => round ? points[(i + count) % count] : points[Math.Clamp( i, 0, count - 1 )];
		Vector3 Way( int i ) => (Of( i + 1 ) - Of( i - 1 )) / MathF.Max( Of( i + 1 ).Distance( Of( i ) ) + Of( i ).Distance( Of( i - 1 ) ), 1 );

		var road = new Road { IsRound = round };
		road.Points.Add( points[0] );
		road.Along.Add( 0 );
		for ( int i = 0; i < (round ? count : count - 1); i++ )
		{
			string note = Get( nodes[i], "script_noteworthy" );
			float at = road.Along[^1];
			if ( note != "" ) road.Marks.Add( (at, note) );
			if ( nodes[i].TryGetValue( "script_float", out var speed ) ) road.Limits.Add( (at, speed.ToFloat() * Mph) );
			var (from, to) = (Of( i ), Of( i + 1 ));
			float length = from.Distance( to );
			var (leave, arrive) = (Way( i ) * length, Way( i + 1 ) * length);
			int parts = Math.Max( 1, (int)(length / RoadStep) );
			for ( int j = 1; j <= parts; j++ )
			{
				float t = j / (float)parts, t2 = t * t, t3 = t2 * t;
				var point = from * (2 * t3 - 3 * t2 + 1) + leave * (t3 - 2 * t2 + t) + to * (3 * t2 - 2 * t3) + arrive * (t3 - t2);
				road.Along.Add( road.Along[^1] + point.Distance( road.Points[^1] ) );
				road.Points.Add( point );
			}
		}
		return road;
	}
}

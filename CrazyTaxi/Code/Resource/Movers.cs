using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>What moves in a city: its water, the Arcade's cable cars and helicopter, the Original's trains.</summary>
sealed class Movers( CrazyTaxiMount host, int stage, CrazyTaxiSight sight )
{
	const float Tick = 60;
	/// <summary>How far off the game shows vehicles, water and place shadows (0x005A0334).</summary>
	static readonly float Far = 3000 * Conv.Scale;

	GameObject _root;

	public void Build()
	{
		_root = new GameObject( true, "movers" );
		foreach ( var (frames, offset) in host.Exe.Flipbooks( stage ) )
		{
			var go = new GameObject( _root, true, "water" );
			go.WorldPosition = Conv.Position( offset );
			var book = go.AddComponent<CrazyTaxiFlipbook>();
			book.Frames = frames.Select( f => host.LoadAt( f, stage ) ).ToList();
			book.Renderer.Model = book.Frames[0];
			sight.Others.Add( new() { Renderer = book.Renderer, Center = go.WorldPosition + book.Frames[0].Bounds.Center, Limit = Far } );
		}
		if ( stage == 1 ) { CableCars(); Helicopter(); Signs(); }
		if ( stage == 2 ) Boards();
		if ( stage == 2 ) foreach ( int route in new[] { 315, 316, 317, 318 } ) Train( route );
	}

	GameObject Vehicle( GameObject parent, int type )
	{
		var (body, shadow) = host.Exe.Vehicle( type );
		var go = new GameObject( parent, true, $"car_{type:X2}" );
		go.AddComponent<ModelRenderer>().Model = host.LoadAt( body, stage );
		sight.Others.Add( new() { Renderer = go.GetComponent<ModelRenderer>(), Limit = Far } );
		var solid = go.AddComponent<ModelCollider>();
		solid.Model = go.GetComponent<ModelRenderer>().Model;
		foreach ( var (model, at) in Traffic.ReadKind( host.Exe, type ).Wheels )
		{
			var wheel = new GameObject( go, true, "wheels" );
			wheel.LocalPosition = Conv.Position( at );
			wheel.AddComponent<ModelRenderer>().Model = host.LoadAt( model, stage );
			sight.Others.Add( new() { Renderer = wheel.GetComponent<ModelRenderer>(), Limit = Far } );
		}
		var volume = new GameObject( go, true, "shadow" ).AddComponent<CrazyTaxiShadowVolume>();
		volume.Model = host.VolumeAt( shadow, stage );
		sight.Shadows.Add( volume );
		return go;
	}

	/// <summary>A lap as it's put together, in game units and seconds; positions and ways faced are the engine's.</summary>
	sealed class Track
	{
		public readonly List<Vector3> Points = new();
		public readonly List<Rotation> Rotations = new();
		public readonly List<float> Times = new();
		public float Now => Times.Count > 0 ? Times[^1] : 0;
		public List<CrazyTaxiRailway.Cue> Cues = new();
		/// <summary>When it is, while it's driven.</summary>
		float _clock;
		public void Sound( uint id ) => Cues.Add( new() { Time = _clock, Sound = id } );

		public void Add( Vector3 point, Rotation rotation, float time ) { Points.Add( point ); Rotations.Add( rotation ); Times.Add( time ); }
		/// <summary>Starts the lap at a later key.</summary>
		public void From( int key )
		{
			Points.RemoveRange( 0, key );
			Rotations.RemoveRange( 0, key );
			Times.RemoveRange( 0, key );
			float start = Times[0];
			Cues = Cues.Where( c => c.Time >= start ).Select( c => c with { Time = c.Time - start } ).ToList();
			for ( int i = 0; i < Times.Count; i++ ) Times[i] -= start;
		}

		public void Wait( float seconds ) => Add( Points[^1], Rotations[^1], Now + seconds );

		/// <summary>
		/// Drives a car along a path a tick at a time, as the game does, until told to stop: <paramref name="wanted"/> gives the
		/// speed (units a tick) it wants at the path point it's nearest, 0 to brake (FUN_00507310, FUN_00507720). Its throttle
		/// opens by 0.001 a tick while it's slower than that, up to twice its weight's share, and shuts when it's faster; it
		/// brakes by its share, or half of it when it's 0.46 too fast (0x005A01C8). What it rolls on takes 0.015 of its speed
		/// a tick (FUN_0051B220, 0x005A08C4), the air 0.0002 (0x005A0FF8). Slopes aren't counted: the throttle makes up for them.
		/// </summary>
		public void Drive( List<Vector3> path, float speed, bool record, Func<int, float> wanted, Func<int, float, bool> done )
		{
			const float Share = 1000f / 10000 * 0.01f + 0.06f; // FUN_00509890: every one of these weighs 10000
			int k = 0;
			float along = 0, throttle = 0, keyed = speed;
			float step = path[0].Distance( path[1] );
			float start = Now;
			if ( record ) Key( path, 0, 0, start );
			for ( int tick = 1; tick < 200000; tick++ )
			{
				int near = along > step / 2 ? k + 1 : k;
				_clock = start + tick / Tick;
				float want = wanted( near ), over = speed - want, brake = 0;
				if ( want == 0 ) { throttle = 0; brake = Share; }
				else if ( over < 0 ) { if ( throttle < 2 * Share ) throttle += 0.001f; }
				else if ( over < 0.23148148f ) throttle *= 0.5f;
				else { throttle = 0; if ( over > 0.46296296f ) brake = Share / 2; }
				if ( throttle > 2 * Share ) throttle = Share;

				bool still = speed == 0;
				speed = MathF.Max( speed + throttle - brake, 0 ) * (1 - 0.015f) * 0.9998f;
				if ( want == 0 && speed < 0.002f ) speed = 0;
				along += speed;
				bool crossed = false;
				while ( along >= step && k + 2 < path.Count )
				{
					along -= step;
					step = path[++k].Distance( path[k + 1] );
					crossed = true;
				}
				bool over_ = done( near, speed ) || (k + 2 >= path.Count && along >= step);
				if ( record && (crossed || over_ || still != (speed == 0) || MathF.Abs( speed - keyed ) > 0.1f) )
				{
					// Standing still is two keys: when it stopped and when it left
					if ( still && speed > 0 ) Wait( start + (tick - 1) / Tick - Now );
					else Key( path, k, (along / MathF.Max( step, 0.001f )).Clamp( 0, 1 ), start + tick / Tick );
					keyed = speed;
				}
				if ( over_ ) return;
			}
		}

		/// <summary>Part of the way from one path point to the next, facing along the path about it: a car stands on it at both ends.</summary>
		void Key( List<Vector3> path, int k, float part, float time )
		{
			Rotation Way( int i ) => Conv.Towards( Conv.Direction( path[Math.Min( i + 1, path.Count - 1 )] - path[Math.Max( i - 1, 0 )] ) );
			Add( Conv.Position( Vector3.Lerp( path[k], path[k + 1], part ) ), Rotation.Slerp( Way( k ), Way( k + 1 ), part ), time );
		}

		public CrazyTaxiRailway Put( GameObject on, List<CrazyTaxiRailway.Car> cars )
		{
			var railway = on.AddComponent<CrazyTaxiRailway>();
			railway.Points = Points;
			railway.Rotations = Rotations;
			railway.Times = Times;
			railway.Cars = cars;
			railway.Cues = Cues;
			return railway;
		}
	}

	/// <summary>
	/// One of the Original's trains (FUN_00509A00): six cars, six route points apart (FUN_00508D20), round a closed route. It
	/// slows by steps into a station and stops two points short of its end (FUN_00507310). Coming to one it tosses a coin,
	/// with the game's own generator, to call there for 300 ticks or run through. The coins here are the same for everyone:
	/// four laps' worth, over and over.
	/// </summary>
	void Train( int route )
	{
		const int Laps = 4;
		var (points, speed) = host.Exe.Route( stage, route, host.SplFile( stage ) );
		var stations = host.Exe.Stations( route );
		int n = points.Count;
		// A lap to get going, those that are kept, and the way back to the first point
		var path = Enumerable.Range( 0, Laps + 1 ).SelectMany( _ => points ).Append( points[0] ).ToList();
		float slow = host.Exe.ReadF32( 0x005A0B50 ), slower = host.Exe.ReadF32( 0x005A0B58 );
		uint coin = (uint)route;
		var track = new Track();
		int wait = 0, state = 0;
		// Brakes as it slows for the second time, and air as it leaves (the end of FUN_00507310)
		void Now( int to )
		{
			if ( to == state + 2 ) track.Sound( 0x050AA9 );
			else if ( to < state ) track.Sound( 0x040AA9 );
			state = to;
		}
		float Wanted( int at )
		{
			int i = at % n;
			foreach ( var (first, last) in stations )
				if ( i > first && i < last )
				{
					if ( wait <= 0 ) { Now( 0 ); return speed; }
					if ( i < last - 2 ) { Now( i < last - 10 ? 1 : 3 ); return i < last - 10 ? slow : slower; }
					wait--;
					Now( 4 );
					return 0;
				}
			coin = coin * 0x41C64E6D + 0x3039;
			wait = (int)(coin >> 16 & 1) * 300;
			Now( 0 );
			return speed;
		}
		track.Drive( path, speed, true, Wanted, ( _, _ ) => false );
		// Drop the first lap
		var begin = Conv.Position( points[0] );
		int cut = Enumerable.Range( 1, track.Points.Count - 2 ).Where( i => track.Times[i] < track.Now / 2 ).MinBy( i => track.Points[i].Distance( begin ) );
		track.From( cut );
		track.Points[^1] = track.Points[0];
		track.Rotations[^1] = track.Rotations[0];

		var go = new GameObject( _root, true, $"train_{route}" );
		int lead = route < 317 ? 0x10 : 0x13;
		var train = track.Put( go, Enumerable.Range( 0, 6 ).Select( i => new CrazyTaxiRailway.Car
		{
			Body = Vehicle( go, i == 0 ? lead : i == 5 ? lead + 2 : lead + 1 ),
			Behind = i * 6 * 30 * Conv.Scale,
		} ).ToList() );
		(train.Rolling, train.Horn) = route < 317 ? (0x020AA9u, 0x070AA9u) : (0x000AA9u, 0x080AA9u);
		if ( route >= 317 ) train.Below = sight;
	}

	/// <summary>
	/// The Arcade's four cable cars (FUN_00509AF0), a quarter of the way round from one another: down route 288, round on the
	/// lower turntable, up route 289 and round on the upper. A car slows over a route's last points and stops three short of
	/// its end (FUN_00507720); the turntable waits three seconds, turns it, and waits again (FUN_00506B40).
	/// </summary>
	void CableCars()
	{
		var spl = host.SplFile( stage );
		var (down, speed) = host.Exe.Route( stage, 288, spl );
		var (up, _) = host.Exe.Route( stage, 289, spl );
		float slow = host.Exe.ReadF32( 0x005A0B60 );
		// FUN_00509AF0's own numbers
		var upper = new Vector3( host.Exe.ReadF32( 0x005A1084 ), host.Exe.ReadF32( 0x005A1080 ), host.Exe.ReadF32( 0x005A107C ) );
		var lower = new Vector3( host.Exe.ReadF32( 0x005A1078 ), host.Exe.ReadF32( 0x005A1074 ), host.Exe.ReadF32( 0x005A1070 ) );
		const float Wait = 0xB4 / Tick;

		var track = new Track();
		var turns = new List<(Vector3 Table, float Start, float Turn, Rotation From, Rotation To)>();
		var path = down;
		int lap = 0;
		// Twice round: the first finds where a car stands when a lap begins
		for ( int leg = 0; leg < 4; leg++ )
		{
			var (next, table) = leg % 2 == 0 ? (up, lower) : (down, upper);
			if ( leg == 2 ) { lap = track.Points.Count; turns.Clear(); }
			int n = path.Count;
			track.Drive( path, 0, true, i => i >= n - 3 ? 0 : i > n - 8 ? slow : speed, ( i, v ) => i >= n - 3 && v == 0 );
			track.Wait( Wait );

			// Turned with the table about its middle, from the way it came to the way the next route leaves, 24 of 65536 a tick
			var middle = Conv.Position( table );
			var from = track.Rotations[^1];
			var arm = track.Points[^1] - middle;
			var to = Conv.Towards( Conv.Direction( next[2] - next[0] ) );
			float angle = MathX.DeltaDegrees( from.Yaw(), to.Yaw() );
			float start = track.Now, turn = MathF.Abs( angle ) / 360 * 65536 / 24 / Tick;
			for ( int i = 1; i <= 16; i++ )
			{
				var turned = Rotation.FromYaw( angle * i / 16 );
				track.Add( middle + turned * arm, turned * from, start + turn * i / 16 );
			}
			var flat = Conv.Towards( (from * Vector3.Backward).WithZ( 0 ) );
			turns.Add( (middle, start, turn, flat, Rotation.FromYaw( angle ) * flat) );
			track.Wait( Wait );

			// On from where it stands, by the next route's points that are ahead of it
			var ahead = (track.Rotations[^1] * Vector3.Backward).WithZ( 0 ).Normal;
			var at = track.Points[^1];
			path = next.SkipWhile( p => Vector3.Dot( Conv.Position( p ) - at, ahead ) < 10 * Conv.Scale ).Prepend( Conv.Game( at ) ).ToList();
		}
		float cut = track.Times[lap];
		track.From( lap );

		var go = new GameObject( _root, true, "cable_cars" );
		var cars = track.Put( go, Enumerable.Range( 0, 4 ).Select( i => new CrazyTaxiRailway.Car { Body = Vehicle( go, 0xF ), Phase = i * 0.25f } ).ToList() );
		(cars.Rolling, cars.Always) = (0x0310A9, true);
		cars.Bells = Enumerable.Range( 0, 4 ).Select( i => host.Exe.ReadU32( 0x00595DF8 + (uint)(4 * i) ) ).ToList();

		foreach ( var (middle, start, turn, from, to) in turns )
		{
			var table = new GameObject( _root, true, "turntable" );
			table.WorldPosition = middle;
			table.AddComponent<ModelRenderer>().Model = host.LoadAt( 0x0C62A1E8, stage );
			var turning = table.AddComponent<CrazyTaxiTurntable>();
			turning.Every = track.Now / 4;
			turning.Start = start - cut;
			turning.Turn = turn;
			turning.Back = turn + 2 * Wait;
			turning.From = from;
			turning.To = to;
		}
	}

	/// <summary>
	/// The Arcade's fourteen signs with lights that go on and off every 51 ticks (FUN_004E5C50): one model with its lights
	/// within 500 units, a plainer one from there on.
	/// </summary>
	void Signs()
	{
		for ( uint at = 0x013A3B78; at < 0x013A3C90; at += 20 )
		{
			var go = new GameObject( _root, true, "sign" );
			go.WorldPosition = Conv.Position( host.Exe.ReadVector( at ) );
			go.WorldRotation = Conv.ObjectRotation( Turn( host.Exe.ReadF32( at + 16 ) ), Turn( host.Exe.ReadF32( at + 12 ) ) );
			var sign = go.AddComponent<CrazyTaxiSign>();
			sign.Near = Part( 0x0C4573C8 );
			sign.NearLights = Part( 0x0C45E598 );
			sign.Distant = Part( 0x0C4537F8 );
			sign.DistantLights = Part( 0x0C457018 );
			sign.Change = 500 * Conv.Scale;
			sign.Limit = Far;

			ModelRenderer Part( uint model )
			{
				var part = new GameObject( go, true, "part" ).AddComponent<ModelRenderer>();
				part.Model = host.LoadAt( model, stage );
				return part;
			}
		}
		static int Turn( float degrees ) => (int)(degrees / 360 * 65536) & 0xFFFF;
	}

	/// <summary>
	/// The Original's four billboards about districts 0x4C and 0x4D, which are sandwich boards' sides drawn large
	/// (FUN_004E56B0).
	/// </summary>
	void Boards()
	{
		var exe = host.Exe;
		Board( 0x0C5BDE50, new Vector3( exe.ReadF32( 0x005A0A78 ), exe.ReadF32( 0x005A0A7C ), exe.ReadF32( 0x005A0A80 ) ), exe.ReadF32( 0x005A0A74 ), new Vector3( exe.ReadF32( 0x005A0A70 ) ) );
		for ( uint i = 0; i < 3; i++ )
			Board( 0x0C5C55D8, new Vector3( exe.ReadF32( 0x005A0A68 ), exe.ReadF32( 0x005A0A6C ), exe.ReadF32( 0x013A3CDC + 4 * i ) ), exe.ReadF32( 0x005A0A64 ), new Vector3( exe.ReadF32( 0x005A0990 ), exe.ReadF32( 0x005A09D8 ), exe.ReadF32( 0x005A09D8 ) ) );

		void Board( uint model, Vector3 at, float tilt, Vector3 size )
		{
			const float Units = 65536 / (2 * MathF.PI);
			var go = new GameObject( _root, true, "board" );
			go.WorldPosition = Conv.Position( at );
			go.WorldRotation = Conv.ObjectRotation( (int)(exe.ReadF32( 0x005A0994 ) * Units), (int)(tilt * Units) );
			// The game's x, y and z are the engine's -y, z and -x
			go.WorldScale = new Vector3( size.z, size.x, size.y );
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = host.LoadAt( model, stage );
		}
	}

	/// <summary>The helicopter and its rotor (0x0C627F40, 0x0C629978: FUN_0050A110).</summary>
	void Helicopter()
	{
		var (region, home) = host.Exe.Helicopter();
		var go = new GameObject( _root, true, "helicopter" );
		go.WorldPosition = Conv.Position( home );
		go.AddComponent<ModelRenderer>().Model = host.LoadAt( 0x0C627F40, stage );
		var rotor = new GameObject( go, true, "rotor" );
		rotor.AddComponent<ModelRenderer>().Model = host.LoadAt( 0x0C629978, stage );
		var pilot = go.AddComponent<CrazyTaxiHelicopter>();
		pilot.Rotor = rotor;
		// Its shadow is a round one, twenty units about (0x0059FA0C)
		var spot = new GameObject( _root, true, "helicopter_shadow" );
		spot.WorldScale = 20;
		spot.AddComponent<ModelRenderer>().Model = host.LoadAt( 0x0C55F218, stage );
		pilot.Spot = spot;
		pilot.Home = Conv.Position( home );
		pilot.Region = region.Select( c => { var p = Conv.Position( new Vector3( c.x, 0, c.y ) ); return new Vector2( p.x, p.y ); } ).ToList();
		pilot.Ahead = 1000 * Conv.Scale;
		pilot.Above = 200 * Conv.Scale;
	}
}

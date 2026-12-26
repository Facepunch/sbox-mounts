namespace WorldAtWar;

/// <summary>A place to use the teleporters: one of the pads, or the mainframe.</summary>
[Hide]
public sealed class TeleportPad : Component, IShop
{
	/// <summary>Its number, or -1 for the mainframe.</summary>
	internal int Pad { get; set; }

	string IShop.Id => $"teleporter_{Pad}";
	IEnumerable<Vector3> IShop.Counters => [WorldPosition];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => ZombiesMode.Current?.OfferPad( Pad );
	bool IShop.Sell( PlayerController player ) => ZombiesMode.Current?.UsePad( Pad ) == true;
}

/// <summary>Shows and lets hear what the teleporters do, by what the host says. Every machine has its own.</summary>
[Hide]
public sealed class Teleporters : Component
{
	// The numbers that the game's scripts have for its effects
	const int AllLinked = 101, PadLinked = 102, CoreStart = 105, CoreEnd = 106, FirstPad = 200, PadStep = 100, PadStart = 2, PadEnd = 1, FirstRoom = 901;
	const string Spark = "maps/zombie/fx_zombie_wire_spark", RedGlow = "maps/zombie/fx_zombie_light_glow_red", GreenGlow = "maps/zombie/fx_zombie_light_glow_green";
	const float WireStep = 0.1f, WarmTime = 2, Buzz = 1.2f, FlatSoundTime = 1.7f, BlinkTime = 0.5f, GreenDelay = 1.5f;
	const float DoorTime = 1.5f, QuakeRange = 3700, QuakePower = 0.05f, PathDelay = 0.15f;
	/// <summary>How far down the door is after each link.</summary>
	static float[] DoorWay => [0, 35, 60, 120];

	internal TeleportPlan Plan { get; set; }
	internal GameObject Door { get; set; }
	internal GameObject[] DoorWalls { get; set; } = [];
	/// <summary>One for each lamp of the plan.</summary>
	internal GameObject[] Lamps { get; set; } = [];
	/// <summary>How a lamp looks when it's off, red and green.</summary>
	internal Model[] LampLooks { get; set; } = [];

	readonly List<(TimeUntil When, Action Do)> _later = [];
	readonly Dictionary<int, List<LiveEffect>> _stays = [];
	readonly List<SoundHandle> _loops = [];
	int[] _lampStates = [];
	LiveEffect[] _glows = [];
	LiveEffect _room;
	PadPhase _phase;
	int _links, _second, _roomNumber = -1;
	bool _checked, _solid = true, _hummed, _wantsPaths;
	float _doorFrom, _door;
	TimeSince _sinceDoor = 100, _sinceAll = 100;
	TimeSince _sinceSpark = 100;
	TimeUntil _hitch, _paths;
	int _sparkPad;

	static ZombiesMode Mode => ZombiesMode.Current;
	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static SoundLibrary Sounds => Mount?.Sounds;

	protected override void OnStart()
	{
		_lampStates = Enumerable.Repeat( 0, Lamps.Length ).ToArray();
		_glows = new LiveEffect[Lamps.Length];
		_sinceDoor = _sinceAll = _sinceSpark = 100;
		foreach ( var name in Plan.Effects.Where( x => x.Number is >= AllLinked and <= CoreEnd or >= FirstPad and < FirstPad + PadStep * 3 or >= FirstRoom and < FirstRoom + 4 ).Select( x => x.Name ).Distinct() ) Mount?.Pictures?.Prepare( name );
	}

	void Later( float delay, Action what ) => _later.Add( (delay, what) );

	/// <summary>Set off everything with a number.</summary>
	void Explode( int number )
	{
		foreach ( var effect in Plan.Effects.Where( x => x.Number == number ) )
		{
			void play()
			{
				if ( EffectSystem.Play( Scene, effect.Name, effect.At ) is not { } live ) return;
				if ( !_stays.TryGetValue( number, out var list ) ) _stays[number] = list = [];
				list.RemoveAll( x => x.Done );
				list.Add( live );
			}
			if ( effect.Delay > 0 ) Later( effect.Delay, play );
			else play();
		}
	}

	/// <summary>Let the loudspeakers say something, after a buzz.</summary>
	void Say( string line, float delay = 0 )
	{
		Later( delay, () => Everywhere( "pa_buzz" ) );
		Later( delay + Buzz, () => Everywhere( line ) );
	}

	static void Everywhere( string sound )
	{
		foreach ( var place in ZombiesMode.Speakers ) Sounds?.PlayAt( sound, place );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode || Application.IsDedicatedServer && !Networking.IsHost ) return;
		foreach ( var step in _later.Where( x => x.When ).ToArray() )
		{
			_later.Remove( step );
			step.Do();
		}
		int links = mode.Links;
		if ( links < _links ) StartOver();
		if ( mode.Pads != _phase )
		{
			var before = _phase;
			_phase = mode.Pads;
			if ( _checked ) Begin( mode, before );
		}
		if ( links != _links )
		{
			for ( int pad = 0; pad < Plan.Pads.Length; pad++ ) if ( mode.IsLinked( pad ) && !_stays.ContainsKey( PadLinked + pad ) ) ShowLink( pad );
			_links = links;
			if ( links >= Plan.Pads.Length ) ShowAllLinked();
			(_doorFrom, _sinceDoor, _hitch) = (_door, _checked ? 0 : 100, Game.Random.Float( 4, 16 ));
			if ( _checked ) Sounds?.PlayAt( "packa_door_2", Plan.Door.At.Position );
		}
		_checked = true;
		if ( _phase == PadPhase.Counting ) Count( 30 - (int)MathF.Floor( MathF.Max( 0, 31 - mode.PadsNext ) ) );
		MoveDoor();
		MoveSpark();
		ShowLamps( mode );
		ShowRoom();
	}

	void Begin( ZombiesMode mode, PadPhase before )
	{
		var pad = Plan.Pads[mode.ActivePad];
		int number = FirstPad + PadStep * mode.ActivePad;
		switch ( _phase )
		{
			case PadPhase.Counting:
				_second = 0;
				Everywhere( "pa_buzz" );
				Everywhere( "pa_audio_link_start" );
				break;
			case PadPhase.Ready when before == PadPhase.Counting && mode.IsPlaying:
				Say( "pa_audio_link_fail" );
				break;
			case PadPhase.Wiring:
				Say( $"pa_audio_act_pad_{mode.ActivePad}" );
				(_sparkPad, _sinceSpark) = (mode.ActivePad, 0);
				Sounds?.PlayAt( "tele_spark_hit", pad.Wire.FirstOrDefault( Plan.Core ) );
				if ( Sounds?.Play( "tele_spark_loop", GameObject, Vector3.Zero ) is { } crackle )
				{
					crackle.FollowParent = false;
					_crackle?.Stop();
					_crackle = crackle;
				}
				EffectSystem.PlayOn( Scene, Spark, () => this.IsValid() && SparkAt() is { } at ? new Transform( at, Rotation.LookAt( Vector3.Up ) ) : null );
				break;
			case PadPhase.Warming:
				Explode( number + PadStart );
				Explode( CoreStart );
				Hear( pad.Sounds, "_warmup" );
				Later( WarmTime, () => Hear( pad.Sounds, "_cooldown" ) );
				Later( WarmTime, () => Hear( Plan.CoreSounds, "_warmup" ) );
				Later( WarmTime, () => Hear( Plan.CoreSounds, "_cooldown" ) );
				Later( FlatSoundTime, () =>
				{
					if ( !ZombiesMode.IsNearPad( mode.Me ) ) return;
					Sounds?.PlayFlat( "teleport_2d_fnt" );
					Sounds?.PlayFlat( "teleport_2d_rear" );
				} );
				break;
			case PadPhase.Away:
				Explode( number + PadEnd );
				break;
			case PadPhase.Cooling:
				Explode( CoreEnd );
				Say( "pa_teleport_finish", 1 );
				break;
		}
	}

	static void Hear( (string Sound, Vector3 At)[] places, string what )
	{
		foreach ( var (sound, at) in places ) Sounds?.PlayAt( sound + what, at );
	}

	/// <summary>The loudspeakers count the last seconds.</summary>
	void Count( int left )
	{
		if ( left == _second || left is < 1 or > 30 ) return;
		_second = left;
		Sounds?.PlayFlat( "clock_tick_1sec" );
		if ( left is 20 or 15 or <= 10 ) Everywhere( $"pa_audio_link_{left}" );
	}

	SoundHandle _crackle;

	/// <summary>Where the spark on the wire is, or null when it has arrived.</summary>
	Vector3? SparkAt()
	{
		var wire = Plan.Pads[_sparkPad].Wire;
		float step = _sinceSpark / WireStep;
		return (int)step >= wire.Length - 1 ? null : Vector3.Lerp( wire[(int)step], wire[(int)step + 1], step % 1 );
	}

	void MoveSpark()
	{
		if ( _crackle is null ) return;
		if ( SparkAt() is { } at ) _crackle.Position = at;
		else
		{
			_crackle.Stop( 0.1f );
			_crackle = null;
		}
	}

	void ShowLink( int pad )
	{
		Explode( PadLinked + pad );
		foreach ( var (sound, at) in Plan.Pads[pad].Loops ) Hum( Sounds?.FirstOf( sound, "power_loop" ), at );
	}

	void ShowAllLinked()
	{
		Explode( AllLinked );
		foreach ( var (sound, at) in Plan.CoreLoops ) Hum( sound, at );
		_sinceAll = _checked ? 0 : 100;
		if ( !_checked ) return;
		Sounds?.PlayFlat( "linkall_2d" );
		if ( Scene.Camera is { } camera && camera.WorldPosition.Distance( Plan.Core ) is < QuakeRange and var far )
			for ( int i = 0; i < 5; i++ ) Later( i * 0.4f, () => { if ( camera.IsValid() ) camera.AddPunch( Angles.Random * QuakePower * (1 - far / QuakeRange), 1, 0.4f ); } );
	}

	void Hum( string sound, Vector3 at )
	{
		if ( Sounds?.Play( sound, GameObject, WorldTransform.PointToLocal( at ) ) is { } loop ) _loops.Add( loop );
	}

	void MoveDoor()
	{
		if ( !Door.IsValid() ) return;
		float done = MathX.Clamp( _sinceDoor / DoorTime, 0, 1 );
		// It starts slowly
		_door = MathX.Lerp( _doorFrom, DoorWay[Math.Clamp( _links, 0, DoorWay.Length - 1 )], done * done );
		Door.WorldPosition = Plan.Door.At.Position - Vector3.Up * _door;
		if ( _links is > 0 and < 3 && _hitch )
		{
			_hitch = Game.Random.Float( 4, 16 );
			Sounds?.PlayAt( "packa_door_hitch", Plan.Door.At.Position );
		}
		bool solid = _links < Plan.Pads.Length;
		if ( solid != _solid )
		{
			_solid = solid;
			foreach ( var collider in DoorWalls.Append( Door ).Where( x => x.IsValid() ).SelectMany( x => x.GetComponentsInChildren<Collider>( true ) ) ) collider.Enabled = solid;
			(_paths, _wantsPaths) = (PathDelay, true);
		}
		if ( !_wantsPaths || !_paths ) return;
		_wantsPaths = false;
		Scene.NavMesh.RequestTilesGeneration( BBox.FromPositionAndSize( Plan.Door.At.Position, 300 ) );
	}

	/// <summary>The maps on the walls show which pads are linked, and blink while one waits.</summary>
	void ShowLamps( ZombiesMode mode )
	{
		for ( int i = 0; i < Lamps.Length && i < _lampStates.Length; i++ )
		{
			int pad = Plan.Lamps[i].Pad;
			bool green = pad < 0 ? _links >= Plan.Pads.Length && _sinceAll > GreenDelay : mode.IsLinked( pad ) && (_phase != PadPhase.Wiring || pad != mode.ActivePad);
			int state = green ? 2 : !mode.HasPower || pad < 0 && _phase == PadPhase.Counting && RealTime.Now % (BlinkTime * 2) > BlinkTime ? 0 : 1;
			if ( state == _lampStates[i] ) continue;
			_lampStates[i] = state;
			if ( Lamps[i].IsValid() && LampLooks.ElementAtOrDefault( state ) is { } look && Lamps[i].GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = look;
			_glows[i]?.Stop();
			_glows[i] = state == 0 ? null : EffectSystem.Play( Scene, state == 1 ? RedGlow : GreenGlow, Plan.Lamps[i].Shape.At.Position, Plan.Lamps[i].Way );
		}
	}

	/// <summary>The pictures in the dark rooms are only there while someone looks at them.</summary>
	void ShowRoom()
	{
		var at = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		int room = Array.FindIndex( Plan.Rooms, x => x.Position.Distance( at ) < 150 );
		if ( room == _roomNumber ) return;
		_roomNumber = room;
		_room?.Stop();
		_room = room < 0 || Plan.Effects.FirstOrDefault( x => x.Number == FirstRoom + room ) is not { } effect ? null : EffectSystem.Play( Scene, effect.Name, effect.At );
	}

	/// <summary>A new game begins.</summary>
	void StartOver()
	{
		foreach ( var effect in _stays.Values.SelectMany( x => x ) ) effect.Stop();
		foreach ( var loop in _loops ) loop.Stop( 0.3f );
		_stays.Clear();
		_loops.Clear();
		_later.Clear();
	}

	protected override void OnDestroy()
	{
		StartOver();
		_crackle?.Stop();
		_room?.Stop();
	}
}

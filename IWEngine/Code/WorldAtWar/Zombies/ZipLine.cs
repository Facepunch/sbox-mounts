namespace IWEngine.WorldAtWar;

enum ZipPhase { Idle, Pulling, Starting, Riding, Stopping, Resting }

/// <summary>What the zip line is up to, in one number so that all of it arrives together.</summary>
/// <param name="Down">The cage is at the hut.</param>
/// <param name="Awake">Someone has turned it on.</param>
/// <param name="ByLever">It was the lever that started it.</param>
/// <param name="Open">The gate at the balcony is open.</param>
readonly record struct ZipState( ZipPhase Phase, bool Down, bool Awake, bool ByLever, bool Open )
{
	public int Pack() => (int)Phase + (Down ? 8 : 0) + (Awake ? 16 : 0) + (ByLever ? 32 : 0) + (Open ? 64 : 0);
	public static ZipState Unpack( int from ) => new( (ZipPhase)(from & 7), (from & 8) != 0, (from & 16) != 0, (from & 32) != 0, (from & 64) != 0 );
}

/// <summary>A place to use the zip line: the lever, the cage itself, or the gate that says why it's closed.</summary>
[Hide]
public sealed class ZipCounter : Component, IShop
{
	internal ZipLine Line { get; set; }
	internal int Kind { get; set; }
	internal const int Lever = 0, Cage = 1, Gate = 2;

	string IShop.Id => $"zipline_{Kind}";
	/// <summary>It doesn't matter where one looks in the cage, so there is something close by everywhere.</summary>
	IEnumerable<Vector3> IShop.Counters => !Line.IsValid() ? [] : Kind == Cage ? Line.Plan.Spots.Append( WorldPosition ).Select( x => x + Line.Offset ) : [WorldPosition];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Line.IsValid() ? Line.Offer( player, Kind ) : null;
	bool IShop.Sell( PlayerController player ) => Line.IsValid() && Line.Begin( player, Kind );
}

/// <summary>
/// The zip line, by the rules of the original script. The host decides when it goes and what it hits, every machine moves
/// its own cage, and riders keep themselves in it.
/// </summary>
[Hide]
public sealed class ZipLine : Component
{
	const int Cost = 1500;
	const float LeverTime = 0.5f, HandleDelay = 0.1f, HandleTime = 0.5f, HandleRoll = 65, SettleTime = 0.6f, RestTime = 40;
	/// <summary>How long the cage takes from one point to the next at first, and how that changes along the way.</summary>
	const float FirstStep = 0.3f, StepChange = 0.017f, StepOverlap = 0.022f;
	const float PulleyTurn = 1800, PulleyTime = 4.8f, GateTurn = 80, GateTime = 1, PathDelay = 0.15f;
	/// <summary>Those in its way only get hurt well away from both ends.</summary>
	const int FirstHit = 4, LastHit = 24;
	const float Tall = 64, LiftRoom = 60;

	internal ZipPlan Plan { get; set; }
	internal GameObject Cage { get; set; }
	internal GameObject[] Walls { get; set; } = [];
	internal GameObject Handle { get; set; }
	internal GameObject HandleBox { get; set; }
	internal GameObject[] Pulleys { get; set; } = [];
	internal GameObject Gate { get; set; }
	internal GameObject Edge { get; set; }
	internal GameObject Lever { get; set; }
	internal Vector3[][] Inside { get; set; } = [];
	internal Vector3[][] Reach { get; set; } = [];
	internal Vector3[][] Start { get; set; } = [];

	readonly List<SoundHandle> _loops = [];
	float[] _times;
	ZipState _state;
	ZipPhase _hosted;
	TimeSince _since = 100, _sinceGate = 100;
	TimeUntil _next, _nextCreak, _paths;
	bool _checked, _solid = true, _wantsPaths;
	float _pulled;

	static ZombiesMode Mode => ZombiesMode.Current;
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	/// <summary>When the cage gets to each point, in seconds.</summary>
	float[] Times
	{
		get
		{
			if ( _times is not null ) return _times;
			int count = Plan.Way.Length;
			var times = new float[count];
			float step = FirstStep;
			for ( int i = 0; i < count - 1; i++ )
			{
				if ( i > count * 0.666f ) step += StepChange;
				else if ( i < count * 0.333f ) step -= StepChange;
				times[i + 1] = times[i] + step - StepOverlap;
			}
			return _times = times;
		}
	}

	internal float RideTime => Times[^1];

	/// <summary>How far the cage is from the balcony.</summary>
	internal Vector3 Offset => OffsetAt( _state, _since );

	Vector3 OffsetAt( ZipState state, float since )
	{
		if ( state.Phase != ZipPhase.Riding ) return state.Down ? Plan.Way[^1] - Plan.Way[0] : Vector3.Zero;
		int step = StepAt( since, out float part );
		var way = Plan.Way;
		return (state.Down ? Vector3.Lerp( way[^(step + 1)], way[^(step + 2)], part ) : Vector3.Lerp( way[step], way[step + 1], part )) - way[0];
	}

	int StepAt( float since, out float part )
	{
		int step = 0;
		while ( step < Times.Length - 2 && Times[step + 1] <= since ) step++;
		part = Math.Clamp( (since - Times[step]) / (Times[step + 1] - Times[step]), 0, 1 );
		return step;
	}

	bool IsInside( Vector3 feet, Vector3 offset ) => Trap.IsIn( Inside, Plan.Inside.At.Position + offset, feet, Tall, 0 );

	internal (string Title, int Cost, string Problem)? Offer( PlayerController player, int kind )
	{
		if ( Plan is null || Mode is not { } mode ) return null;
		var state = mode.Zip;
		if ( kind == ZipCounter.Gate ) return state.Open ? null : ("", 0, ZombiesMode.PadWords( "ZOMBIE_ZIPLINE_DEACTIVATED", "Zipline must be activated before use" ));
		if ( state.Phase != ZipPhase.Idle ) return null;
		var use = (ZombiesMode.PadWords( "ZOMBIE_ZIPLINE_USE", "activate the Zipline" ), Cost, (string)null);
		if ( kind == ZipCounter.Cage ) return state.Awake && IsInside( player.WorldPosition, Offset ) ? use : null;
		if ( !state.Awake ) return Plan.Doors.Length == 0 || Plan.Doors.Any( mode.IsOpen ) ? (ZombiesMode.PadWords( "ZOMBIE_ZIPLINE_ACTIVATE", "turn on the Zipline" ), 0, null) : null;
		// The lever only calls the cage down
		return state.Down ? null : use;
	}

	internal bool Begin( PlayerController player, int kind )
	{
		if ( Mode is not { } mode || mode.Zip is not { Phase: ZipPhase.Idle } state || kind == ZipCounter.Gate ) return false;
		if ( !state.Awake ) mode.Talk( player, "vox_zipline", LeverTime + 0.12f );
		bool lever = kind == ZipCounter.Lever;
		Enter( mode, state with { Phase = lever ? ZipPhase.Pulling : ZipPhase.Starting, Awake = true, ByLever = lever } );
		return true;
	}

	void Enter( ZombiesMode mode, ZipState state )
	{
		mode.Zip = state;
		_hosted = state.Phase;
		_next = state.Phase switch { ZipPhase.Pulling => LeverTime, ZipPhase.Starting => HandleDelay + HandleTime, ZipPhase.Riding => RideTime, ZipPhase.Stopping => SettleTime, ZipPhase.Resting => RestTime + LeverTime, _ => 0 };
		if ( state.Phase != ZipPhase.Starting ) return;
		var offset = OffsetAt( state, 0 );
		foreach ( var zombie in Prey( Start, Plan.Start, offset ) ) zombie.Fling( Vector3.Zero, false );
		mode.Board( ZombiesMode.Alive( Scene ).Where( x => !ZombiesMode.IsDown( x ) && IsInside( x.WorldPosition, offset ) ), Plan.Spots.Select( x => x + offset ).ToArray() );
	}

	WarZombie[] Prey( Vector3[][] blocks, PartPlan area, Vector3 offset ) =>
		Scene.GetAllComponents<WarZombie>().Where( x => !x.IsDying && !x.IsDoomed && Trap.IsIn( blocks, area.At.Position + offset, x.WorldPosition, Tall, Trap.Body ) ).ToArray();

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Plan is null || Mode is not { } mode ) return;
		var state = mode.Zip;
		if ( state.Phase == ZipPhase.Idle || state.Phase != _hosted )
		{
			_hosted = ZipPhase.Idle;
			if ( state.Phase != ZipPhase.Idle ) mode.Zip = default;
			return;
		}
		if ( state.Phase == ZipPhase.Riding ) Hit( mode, state );
		if ( !_next ) return;
		Enter( mode, state.Phase switch
		{
			ZipPhase.Riding => state with { Phase = ZipPhase.Stopping, Down = !state.Down },
			ZipPhase.Stopping => state with { Phase = ZipPhase.Resting, Open = true },
			ZipPhase.Resting => state with { Phase = ZipPhase.Idle, ByLever = false },
			_ => state with { Phase = state.Phase + 1 }
		} );
		if ( mode.Zip.Phase == ZipPhase.Resting ) mode.Leave();
	}

	void Hit( ZombiesMode mode, ZipState state )
	{
		float since = RideTime - _next;
		var offset = OffsetAt( state, since );
		var way = (OffsetAt( state, since + 0.1f ) - offset) * 10;
		foreach ( var zombie in Prey( Reach, Plan.Reach, offset ) ) zombie.Fling( way * 0.5f + Vector3.Up * 60, false );
		if ( StepAt( since, out _ ) is < FirstHit or >= LastHit ) return;
		foreach ( var player in ZombiesMode.Alive( Scene ).Where( x => !ZombiesMode.IsDown( x ) && Trap.IsIn( Reach, Plan.Reach.At.Position + offset, x.WorldPosition, Tall, Trap.Body ) ).ToArray() ) mode.HitByCage( player );
	}

	protected override void OnStart()
	{
		// Maps are built while another clock runs
		_since = _sinceGate = 100;
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode || Application.IsDedicatedServer && !Networking.IsHost ) return;
		Follow( mode );
		Place( Cage, Plan.Cage );
		Place( HandleBox, Plan.HandleBox );
		for ( int i = 0; i < Walls.Length; i++ ) Place( Walls[i], Plan.Walls[i] );
		if ( Handle.IsValid() )
		{
			Handle.WorldPosition = Plan.Handle.At.Position + Offset;
			float done = Math.Clamp( (_since - HandleDelay) / HandleTime, 0, 1 );
			float share = _state.Phase switch { ZipPhase.Starting => done, ZipPhase.Riding => 1, ZipPhase.Stopping => 1 - done, _ => 0 };
			// By the time it stops, it already counts as being at the other end
			bool goesDown = _state.Down == (_state.Phase == ZipPhase.Stopping);
			Handle.WorldRotation = Rotation.From( 0, -19.6f, HandleRoll * share * (goesDown ? -1 : 1) );
		}
		MoveLever();
		MoveGate();
		if ( _state.Phase != ZipPhase.Riding ) return;
		float turn = PulleyTurn * Math.Clamp( _since / PulleyTime, 0, 1 );
		for ( int i = 0; i < Pulleys.Length; i++ ) if ( Pulleys[i].IsValid() ) Pulleys[i].WorldRotation = Plan.Pulleys[i].At.Rotation * Rotation.FromYaw( turn );
		if ( !_nextCreak || Plan.Ropes.Length == 0 ) return;
		// Each of the ropes does this by itself in the original
		_nextCreak = Game.Random.Float( 0.3f, 0.8f ) / Plan.Ropes.Length;
		var rope = Game.Random.FromArray( Plan.Ropes );
		Sounds?.PlayAt( rope.Sound, rope.At );
	}

	void Place( GameObject thing, PartPlan part )
	{
		if ( thing.IsValid() ) thing.WorldPosition = part.At.Position + Offset;
	}

	/// <summary>See what the host says.</summary>
	void Follow( ZombiesMode mode )
	{
		var state = mode.Zip;
		if ( state != _state )
		{
			var before = _state;
			_state = state;
			if ( state.Phase != before.Phase ) _since = 0;
			if ( state.Open != before.Open )
			{
				_sinceGate = _checked ? 0 : 100;
				if ( state.Open && _checked ) Sounds?.PlayAt( "door_rotate_open", Plan.Gate.At.Position );
				LookForWays();
			}
			if ( state.Down != before.Down ) LookForWays();
			if ( _checked && state.Phase != before.Phase ) Hear( before );
		}
		bool solid = _state.Phase is not (ZipPhase.Starting or ZipPhase.Riding);
		if ( solid != _solid || !_checked )
		{
			_solid = solid;
			foreach ( var thing in Walls.Append( Cage ) ) SetSolid( thing, solid );
			if ( solid && _checked ) LiftUp( mode );
		}
		// Zombies can't walk off the balcony while there is no cage
		SetSolid( Edge, _state.Down || _state.Phase == ZipPhase.Riding );
		_checked = true;
		if ( !_wantsPaths || !_paths ) return;
		_wantsPaths = false;
		Scene.NavMesh.RequestTilesGeneration( BBox.FromPositionAndSize( Plan.Gate.At.Position, 500 ) );
	}

	void LookForWays() => (_paths, _wantsPaths) = (GateTime + PathDelay, true);

	static void SetSolid( GameObject thing, bool solid )
	{
		if ( !thing.IsValid() ) return;
		foreach ( var collider in thing.GetComponentsInChildren<Collider>( true ) ) if ( collider.Enabled != solid ) collider.Enabled = solid;
	}

	/// <summary>Whoever stood where the cage came down is in it now, and not under its floor.</summary>
	void LiftUp( ZombiesMode mode )
	{
		if ( mode.Me is not { } me || Plan.Spots.Length == 0 ) return;
		float floor = Plan.Spots[0].z + Offset.z;
		if ( me.WorldPosition.z < floor && me.WorldPosition.z > floor - LiftRoom && IsInside( me.WorldPosition.WithZ( floor + 1 ), Offset ) ) me.WorldPosition = me.WorldPosition.WithZ( floor + 2 );
	}

	void Hear( ZipState before )
	{
		if ( _state.Phase == ZipPhase.Pulling ) Sounds?.PlayAt( "switch", Plan.Switch );
		if ( _state.Phase == ZipPhase.Starting )
		{
			foreach ( var (loop, start, at) in Plan.Wheels )
			{
				if ( start is not null ) Sounds?.PlayAt( start, at );
				if ( loop is not null && Sounds?.Play( loop, GameObject, WorldTransform.PointToLocal( at ) ) is { } sound ) _loops.Add( sound );
			}
		}
		if ( _state.Phase is ZipPhase.Starting or ZipPhase.Riding || _loops.Count == 0 ) return;
		Quiet();
		foreach ( var (_, start, at) in Plan.Wheels ) if ( start is not null ) Sounds?.PlayAt( "motor_stop_left", at );
		if ( before.Phase == ZipPhase.Riding ) Sounds?.PlayAt( "platform_bang", Plan.Cage.At.Position + Offset );
	}

	void MoveLever()
	{
		bool down = _state.ByLever && _state.Phase != ZipPhase.Idle && !(_state.Phase == ZipPhase.Resting && _since > RestTime);
		float goal = down ? 1 : 0;
		if ( _pulled == goal || !Lever.IsValid() ) return;
		if ( !down && _pulled == 1 && _state.Phase == ZipPhase.Resting ) Sounds?.PlayAt( "switch", Plan.Switch );
		_pulled = MathX.Approach( _pulled, goal, Time.Delta / LeverTime );
		var angles = Plan.Lever.Angles;
		Lever.WorldRotation = Rotation.From( angles.x + Plan.Lever.Turn * _pulled, angles.y, angles.z );
	}

	void MoveGate()
	{
		if ( !Gate.IsValid() ) return;
		float done = Math.Clamp( _sinceGate / GateTime, 0, 1 );
		Gate.WorldRotation = Rotation.FromYaw( GateTurn * (_state.Open ? done : 0) ) * Plan.Gate.At.Rotation;
		// Nobody gets pushed around by it
		SetSolid( Gate, !_state.Open || done >= 1 && !(Mode?.Me is { } me && me.WorldPosition.Distance( Plan.Gate.At.Position ) < LiftRoom + 30) );
	}

	/// <summary>Keep a rider where they stand in the cage, on their own machine.</summary>
	/// <returns>Whether the cage still carries them.</returns>
	internal bool Carry( PlayerController me, int spot )
	{
		if ( Plan is null || Mode is not { } mode || Plan.Spots.Length == 0 ) return false;
		// The keys come before the cage itself looks
		Follow( mode );
		if ( _state.Phase is not (ZipPhase.Starting or ZipPhase.Riding) && !(_state.Phase == ZipPhase.Stopping && _since < HandleDelay) ) return false;
		me.WorldPosition = Plan.Spots[spot % Plan.Spots.Length] + Offset + Vector3.Up;
		if ( me.Body.IsValid() ) me.Body.Velocity = Vector3.Zero;
		return true;
	}

	void Quiet()
	{
		foreach ( var loop in _loops ) loop.Stop( 0.1f );
		_loops.Clear();
	}

	protected override void OnDestroy() => Quiet();
}

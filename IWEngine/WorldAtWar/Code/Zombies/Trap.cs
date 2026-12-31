namespace WorldAtWar;

enum TrapPhase { Ready, Starting, On, Resting }

/// <summary>One of the levers of a trap.</summary>
[Hide]
public sealed class TrapLever : Component, IShop
{
	internal Trap Trap { get; set; }
	internal int Number { get; set; }

	string IShop.Id => $"{Trap?.Plan?.Id}_{Number}";
	IEnumerable<Vector3> IShop.Counters => [WorldPosition];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Trap.IsValid() ? Trap.Offer() : null;
	bool IShop.Sell( PlayerController player ) => Trap.IsValid() && Trap.Begin( player, Number );
}

/// <summary>
/// An electric barrier or the flogger, by the rules of the original scripts. The host decides when it runs and who gets
/// hurt, and every machine shows its own.
/// </summary>
[Hide]
public sealed class Trap : Component
{
	const float LeverTime = 0.5f, MotorDelay = 0.5f;
	/// <summary>How wide those who walk into it are, and how tall.</summary>
	internal const float Body = 12;
	const float Tall = 64;
	/// <summary>The log turns this far, and takes this long to get going and to stop.</summary>
	const float LogTurn = 14040, LogEase = 6, MotorsStop = 11, WheelsStop = 17, WheelsFade = 4, WooshSpeed = 140;
	const float LogSolidRoom = 130;
	const string Zapper = "misc/fx_zombie_electric_trap";

	internal TrapPlan Plan { get; set; }
	/// <summary>One for each lever and each lamp of the plan.</summary>
	internal GameObject[] Levers { get; set; } = [];
	internal GameObject[] Lamps { get; set; } = [];
	/// <summary>How a lamp looks when it's off, red and green.</summary>
	internal Model[] LampLooks { get; set; } = [];
	internal GameObject Machine { get; set; }
	internal Model MachineOff { get; set; }
	internal Model MachineOn { get; set; }
	internal GameObject Log { get; set; }
	internal GameObject Pulley { get; set; }
	/// <summary>The corners of what hurts, from where that is.</summary>
	internal Vector3[][] Blocks { get; set; } = [];

	readonly List<LiveEffect> _effects = [];
	readonly List<SoundHandle> _loops = [], _wheels = [];
	readonly List<(TimeUntil When, Action Do)> _later = [];
	LiveEffect[] _glows;
	TrapPhase _phase, _hosted;
	int _lever, _lamp = -1, _lastWoosh;
	float[] _pulled;
	TimeSince _since = 100;
	TimeUntil _next, _nextArc;
	bool _checked, _logSolid = true, _calm = true;

	static ZombiesMode Mode => ZombiesMode.Current;
	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static SoundLibrary Sounds => Mount?.Sounds;
	bool IsFlogger => Plan.Flogger is not null;
	float StartTime => IsFlogger ? LeverTime + MotorDelay : LeverTime;

	/// <summary>Whether people can get to it at all.</summary>
	bool IsReachable => Mode is { } mode && (Plan.Doors is not { Length: > 0 } doors || doors.Any( mode.IsOpen ));

	internal (string Title, int Cost, string Problem)? Offer()
	{
		if ( Plan is null || Mode is not { } mode ) return null;
		if ( Plan.NeedsPower && !mode.HasPower ) return ("", 0, ZombiesMode.PadWords( "ZOMBIE_FLAMES_UNAVAILABLE", "The power must be activated first" ));
		if ( !IsReachable || mode.TrapOf( Plan.Id ).Phase != TrapPhase.Ready ) return null;
		return (IsFlogger ? ZombiesMode.PadWords( "ZOMBIE_ACTIVATE_TRAP", "Activate Trap" ) : ZombiesMode.PadWords( "ZOMBIE_BUTTON_NORTH_FLAMES", "activate the electric barrier" ), Plan.Cost, null);
	}

	/// <summary>Someone has pulled a lever, on the host.</summary>
	internal bool Begin( PlayerController player, int lever )
	{
		if ( Mode is not { } mode || mode.TrapOf( Plan.Id ).Phase != TrapPhase.Ready ) return false;
		mode.SetTrap( Plan.Id, _hosted = TrapPhase.Starting, lever );
		_next = StartTime;
		if ( IsFlogger ) mode.Talk( player, "vox_trap_log", 0.12f );
		else if ( Game.Random.Int( 0, 99 ) < 26 ) mode.Talk( player, "vox_trap_barrel", 0.25f );
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Plan is null || Mode is not { } mode ) return;
		var (phase, lever) = mode.TrapOf( Plan.Id );
		// A new game doesn't wait for anything
		if ( phase == TrapPhase.Ready || phase != _hosted )
		{
			_hosted = phase;
			if ( phase != TrapPhase.Ready ) mode.SetTrap( Plan.Id, _hosted = TrapPhase.Ready, 0 );
			return;
		}
		if ( phase == TrapPhase.On ) Hurt( mode, lever );
		if ( !_next ) return;
		(_hosted, _next) = phase switch { TrapPhase.Starting => (TrapPhase.On, Plan.OnTime), TrapPhase.On => (TrapPhase.Resting, Plan.RestTime), _ => (TrapPhase.Ready, 0) };
		mode.SetTrap( Plan.Id, _hosted, lever );
	}

	void Hurt( ZombiesMode mode, int lever )
	{
		float since = Plan.OnTime - _next;
		var at = IsFlogger ? Plan.Area.At.WithRotation( TurnOf( lever, since ) * Plan.Area.At.Rotation ) : Plan.Area.At;
		foreach ( var zombie in Scene.GetAllComponents<WarZombie>().Where( x => !x.IsDying && !x.IsDoomed && Touches( at, x.WorldPosition, x.IsHound ? Tall / 2 : Tall ) ).ToArray() )
		{
			if ( !IsFlogger )
			{
				zombie.Electrocute();
				continue;
			}
			float ease = Math.Clamp( MathF.Min( since, Plan.OnTime - since ) / LogEase, 0, 1 );
			zombie.Fling( new Vector3( Game.Random.Float( 200, 250 ) * (lever == 0 ? 1 : -1), Game.Random.Float( -35, 35 ), Game.Random.Float( 95, 120 ) ) * ease );
		}
		foreach ( var player in ZombiesMode.Alive( Scene ).Where( x => !ZombiesMode.IsDown( x ) && Touches( at, x.WorldPosition, Tall ) ).ToArray() ) mode.HurtByTrap( player, IsFlogger );
	}

	/// <summary>Whether someone who stands here is in one of the blocks.</summary>
	bool Touches( Transform at, Vector3 feet, float tall )
	{
		if ( feet.WithZ( 0 ).Distance( at.Position.WithZ( 0 ) ) > 500 ) return false;
		if ( !IsFlogger ) return IsIn( Blocks, at.Position, feet, tall, Body );
		foreach ( var block in Blocks )
		{
			var box = BBox.FromPoints( block ).Grow( Body );
			for ( float up = Body; up <= tall; up += Body ) if ( box.Contains( at.PointToLocal( feet + Vector3.Up * up ) ) ) return true;
		}
		return false;
	}

	/// <summary>Whether someone is in one of a few blocks that stand upright, but often at an angle to the map.</summary>
	/// <param name="body">How much of them can stick out.</param>
	internal static bool IsIn( Vector3[][] blocks, Vector3 at, Vector3 feet, float tall, float body ) =>
		blocks.Any( x => feet.z <= at.z + x.Max( y => y.z ) && feet.z + tall >= at.z + x.Min( y => y.z ) && IsInside( x, feet - at, body ) );

	/// <summary>Whether a point is between the outer walls of a block, seen from above.</summary>
	static bool IsInside( Vector3[] block, Vector3 point, float body )
	{
		// No line can separate the two, and only those through two of the corners matter
		foreach ( var a in block )
			foreach ( var b in block )
			{
				var way = (b - a).WithZ( 0 );
				if ( way.Length < 1 ) continue;
				var side = new Vector3( way.y, -way.x, 0 ).Normal;
				if ( block.All( x => Vector3.Dot( (x - a).WithZ( 0 ), side ) < 0.1f ) && Vector3.Dot( (point - a).WithZ( 0 ), side ) > body ) return false;
			}
		return true;
	}

	/// <summary>How far the log has turned, in degrees.</summary>
	float Turned( float time )
	{
		float speed = LogTurn / (Plan.OnTime - LogEase);
		time = Math.Clamp( time, 0, Plan.OnTime );
		if ( time < LogEase ) return speed / LogEase * time * time / 2;
		if ( time > Plan.OnTime - LogEase ) return LogTurn - speed / LogEase * (Plan.OnTime - time) * (Plan.OnTime - time) / 2;
		return speed * (time - LogEase / 2);
	}

	Rotation TurnOf( int lever, float time ) => Rotation.From( Turned( time ) % 360 * (lever == 0 ? -1 : 1), 0, 0 );

	protected override void OnStart()
	{
		// Maps are built while another clock runs
		_since = 100;
		_glows = new LiveEffect[Lamps.Length];
		_pulled = new float[Levers.Length];
		foreach ( var effect in Plan.Sparks.Select( x => x.Effect ).Concat( [Zapper, Plan.GreenGlow, Plan.RedGlow, WarZombie.Jolt, WarZombie.SmallJolt, WarZombie.LogHit] ) ) Mount?.Pictures?.Prepare( effect );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode || Application.IsDedicatedServer && !Networking.IsHost ) return;
		foreach ( var step in _later.Where( x => x.When ).ToArray() )
		{
			_later.Remove( step );
			step.Do();
		}
		var (phase, lever) = mode.TrapOf( Plan.Id );
		if ( phase != _phase )
		{
			var before = _phase;
			(_phase, _since) = (phase, 0);
			if ( phase != TrapPhase.Ready ) _lever = lever;
			if ( _checked ) Change( before );
		}
		_checked = true;
		for ( int i = 0; i < Levers.Length; i++ ) Pull( i );
		ShowLamps( mode );
		if ( IsFlogger ) Swing();
		else if ( _phase == TrapPhase.On && _nextArc )
		{
			// Each of them does this by itself in the original
			_nextArc = Game.Random.Float( 0.1f, 0.5f ) / MathF.Max( 1, Plan.Points.Count( x => x.Hums ) );
			if ( Plan.Points.Where( x => x.Hums ).ToArray() is { Length: > 0 } heard ) Sounds?.PlayAt( "elec_arc", Game.Random.FromArray( heard ).At.Position );
		}
	}

	void Change( TrapPhase before )
	{
		switch ( _phase )
		{
			case TrapPhase.Starting:
				PullSound();
				if ( IsFlogger ) Later( LeverTime, () => Both( "motor_start", Plan.Flogger.Motors ) );
				break;
			case TrapPhase.On:
				if ( IsFlogger ) StartMotors();
				else StartArcs();
				break;
			case TrapPhase.Resting:
				Quiet();
				if ( IsFlogger ) PullSound();
				break;
			default:
				Quiet();
				_later.Clear();
				if ( before == TrapPhase.Resting && Plan.Speaker is { } speaker ) Sounds?.PlayAt( "warning", speaker );
				break;
		}
	}

	void Later( float delay, Action what ) => _later.Add( (delay, what) );

	void PullSound()
	{
		if ( IsFlogger ) foreach ( var at in Plan.Flogger.Switches ) Sounds?.PlayAt( "switch", at );
		else if ( _lever < Levers.Length && Levers[_lever].IsValid() ) Sounds?.PlayAt( "amb_sparks_l_b", Levers[_lever].WorldPosition );
	}

	static void Both( string sound, Vector3[] places )
	{
		Sounds?.PlayAt( $"{sound}_left", places[0] );
		Sounds?.PlayAt( $"{sound}_right", places[1] );
	}

	void Loop( List<SoundHandle> into, string sound, Vector3 at )
	{
		if ( Sounds?.Play( sound, GameObject, WorldTransform.PointToLocal( at ) ) is { } loop ) into.Add( loop );
	}

	void StartArcs()
	{
		foreach ( var (at, hums) in Plan.Points )
		{
			if ( EffectSystem.Play( Scene, Zapper, at ) is { } arc ) _effects.Add( arc );
			if ( !hums ) continue;
			Sounds?.PlayAt( "elec_start", at.Position );
			Loop( _loops, "elec_loop", at.Position );
		}
		foreach ( var (effect, at) in Plan.Sparks ) if ( EffectSystem.Play( Scene, effect, at ) is { } sparks ) _effects.Add( sparks );
		if ( Machine.IsValid() && MachineOn is not null && Machine.GetComponent<ModelRenderer>() is { } look ) look.Model = MachineOn;
	}

	void StartMotors()
	{
		_lastWoosh = 0;
		var places = Plan.Flogger.Motors;
		Loop( _loops, "motor_loop_left", places[0] );
		Loop( _loops, "motor_loop_right", places[1] );
		Loop( _wheels, "wheel_loop", places[0] );
		Loop( _wheels, "belt_loop", places[1] );
		Later( MotorsStop, () =>
		{
			Hush( _loops, 2 );
			Both( "motor_stop", places );
		} );
		Later( WheelsStop, () => Hush( _wheels, WheelsFade ) );
	}

	static void Hush( List<SoundHandle> loops, float fade )
	{
		foreach ( var loop in loops ) loop.Stop( fade );
		loops.Clear();
	}

	void Quiet()
	{
		foreach ( var effect in _effects ) effect.Stop();
		_effects.Clear();
		Hush( _loops, 0.2f );
		Hush( _wheels, 0.5f );
		if ( Machine.IsValid() && MachineOff is not null && Machine.GetComponent<ModelRenderer>() is { } look && look.Model != MachineOff ) look.Model = MachineOff;
	}

	/// <summary>The lever of the flogger goes back up when it's done, the others once they work again.</summary>
	void Pull( int number )
	{
		bool down = number == _lever && (_phase is TrapPhase.Starting or TrapPhase.On || _phase == TrapPhase.Resting && !IsFlogger);
		float goal = down ? 1 : 0;
		if ( _pulled[number] == goal || !Levers[number].IsValid() ) return;
		_pulled[number] = MathX.Approach( _pulled[number], goal, Time.Delta / LeverTime );
		var (angles, turn) = (Plan.Levers[number].Angles, Plan.Levers[number].Turn);
		Levers[number].WorldRotation = Rotation.From( angles.x + turn * _pulled[number], angles.y, angles.z );
	}

	void ShowLamps( ZombiesMode mode )
	{
		int state = Plan.NeedsPower && !mode.HasPower ? 0 : _phase == TrapPhase.Ready && IsReachable ? 2 : 1;
		if ( state == _lamp ) return;
		_lamp = state;
		for ( int i = 0; i < Lamps.Length; i++ )
		{
			if ( Lamps[i].IsValid() && LampLooks.ElementAtOrDefault( state ) is { } look && Lamps[i].GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = look;
			_glows[i]?.Stop();
			_glows[i] = state == 0 || Plan.Lamps[i].Glow is not { } glow ? null : EffectSystem.Play( Scene, state == 1 ? Plan.RedGlow : Plan.GreenGlow, glow );
		}
	}

	void Swing()
	{
		bool turns = _phase == TrapPhase.On;
		if ( turns || !_calm )
		{
			_calm = !turns;
			var turn = turns ? TurnOf( _lever, _since ) : Rotation.Identity;
			if ( Log.IsValid() ) Log.WorldRotation = turn * Plan.Flogger.Log.At.Rotation;
			if ( Pulley.IsValid() ) Pulley.WorldRotation = turn * Plan.Flogger.Pulley.At.Rotation;
		}
		if ( turns )
		{
			// Twice each time around, once it's fast enough
			float now = Turned( _since );
			int half = (int)((now + 90) / 180);
			if ( half > _lastWoosh && (now - Turned( _since - 0.05f )) / 0.05f > WooshSpeed )
				foreach ( var at in Plan.Flogger.Blades ) Sounds?.PlayAt( "blade_right", at );
			_lastWoosh = half;
		}
		bool solid = !turns && (_logSolid || !Scene.GetAllComponents<PlayerController>().Any( x => x.WorldPosition.Distance( Plan.Flogger.Log.At.Position ) < LogSolidRoom ));
		if ( solid == _logSolid || !Log.IsValid() ) return;
		_logSolid = solid;
		foreach ( var collider in Log.GetComponentsInChildren<Collider>( true ) ) collider.Enabled = solid;
	}

	protected override void OnDestroy()
	{
		Quiet();
		foreach ( var glow in _glows ?? [] ) glow?.Stop();
	}
}

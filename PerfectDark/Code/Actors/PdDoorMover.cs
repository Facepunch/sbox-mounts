namespace PerfectDark;

/// <summary>
/// A door that opens. How it moves comes from the level's own record of it: sliding or rising
/// its own size along its doorway, or swinging on its edge; how far, how fast, whether it opens
/// by itself when someone comes near, how long it stays open, and which door opens with it.
/// "Use" on it opens or closes it.
///
/// Not done yet: keys. A door the level marks as needing a key opens like any other, since
/// nothing hands keys out until the level's scripts run.
/// </summary>
public sealed class PdDoorMover : Component, Component.IPressable
{
	[Property] public bool Swings { get; set; }

	/// <summary>Sliding and rising doors: where it has gone to when fully across, from where it is closed.</summary>
	[Property] public Vector3 Travel { get; set; }

	/// <summary>Swinging doors: a point on the hinge, the line it turns about, and which way round.</summary>
	[Property] public Vector3 Hinge { get; set; }
	[Property] public Vector3 Axis { get; set; } = Vector3.Up;
	[Property] public float Sign { get; set; } = 1;

	/// <summary>How open is fully open: a share of its travel, or degrees if it swings.</summary>
	[Property] public float MaxFrac { get; set; } = 1;
	[Property] public float Speed { get; set; }
	[Property] public float Accel { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public float CloseAfter { get; set; }
	[Property] public bool NeedsKey { get; set; }

	/// <summary>What it sounds like setting off to open, setting off to close, arriving open and arriving shut.</summary>
	[Property] public List<SoundEvent> OpeningSounds { get; set; } = new();
	[Property] public List<SoundEvent> ClosingSounds { get; set; } = new();
	[Property] public SoundEvent OpenedSound { get; set; }
	[Property] public SoundEvent ClosedSound { get; set; }

	readonly List<SoundHandle> _sounding = new();

	/// <summary>Each stage first stops what the door was still making: some of its sounds loop until stopped.</summary>
	void Sound( IEnumerable<SoundEvent> sounds )
	{
		foreach ( var playing in _sounding ) if ( playing.IsValid() ) playing.Stop( 0.05f );
		_sounding.Clear();
		foreach ( var sound in sounds )
			if ( sound is not null ) _sounding.Add( Sandbox.Sound.Play( sound, WorldPosition ) );
	}

	protected override void OnDestroy() => Sound( System.Array.Empty<SoundEvent>() );

	/// <summary>The door that opens and closes with this one.</summary>
	[Property] public PdDoorMover Partner { get; set; }

	/// <summary>How near someone has to be for a door that opens by itself, and for it to stay open.</summary>
	const float Near = 130;

	Vector3 _closedPosition;
	Rotation _closedRotation;
	bool _wantOpen, _started;
	float _frac, _speed;
	TimeSince _fullyOpen, _looked;
	readonly Formats.PdDoor _door = new();

	protected override void OnStart()
	{
		(_closedPosition, _closedRotation, _started) = (WorldPosition, WorldRotation, true);
		(_door.MaxFrac, _door.SpeedPerSecond, _door.AccelPerSecond) = (MaxFrac, Speed, Accel);
	}

	/// <summary>Reasons scripts have locked this door for, a bit each. Any set and "use" does nothing.</summary>
	public int LockBits { get; set; }

	public bool IsOpen => _frac >= MaxFrac && _wantOpen;
	public bool IsClosed => _frac <= 0 && !_wantOpen;
	public bool IsOpening => _wantOpen && _frac < MaxFrac;
	public bool IsClosing => !_wantOpen && _frac > 0;

	public bool Press( Component.IPressable.Event e ) => Use();

	/// <summary>Someone pressed "use" on the door. A door scripts have locked stays shut, and says so once in the log.</summary>
	public bool Use()
	{
		if ( GetComponent<PdThing>() is { } thing ) thing.Activated = true;
		if ( LockBits != 0 )
		{
			if ( !_saidLocked ) Log.Info( $"Perfect Dark: door {GameObject.Name} is locked by the level's scripts (reasons {LockBits:x})" );
			_saidLocked = true;
			return false;
		}
		Log.Info( $"Perfect Dark: door {GameObject.Name} used; {(_wantOpen ? "closing" : "opening")}, {(Swings ? "swings" : "slides")} to {MaxFrac:0.##} at {Speed:0.##} a second" );
		Ask( !_wantOpen, true );
		return true;
	}

	bool _saidLocked;
	int _heading;

	/// <summary>Fully open at once, with no travelling.</summary>
	public void SnapOpen()
	{
		_wantOpen = true;
		_frac = MaxFrac - 0.0001f;
		_speed = 0;
	}

	/// <summary>Open or close, taking the partner along.</summary>
	public void Ask( bool open, bool tellPartner )
	{
		_wantOpen = open;
		if ( tellPartner && Partner.IsValid() ) Partner.Ask( open, false );
	}

	bool SomeoneNear()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( player.WorldPosition.Distance( _closedPosition ) < Near ) return true;
		return false;
	}

	protected override void OnUpdate()
	{
		if ( !_started || IsProxy ) return;

		// Look around a few times a second, not every frame.
		if ( _looked > 0.25f )
		{
			_looked = 0;
			if ( Automatic && !_wantOpen && SomeoneNear() ) Ask( true, true );
			else if ( _wantOpen && CloseAfter > 0 && _frac >= MaxFrac && _fullyOpen > CloseAfter && !SomeoneNear() ) Ask( false, true );
		}

		float before = _frac;
		Formats.PdDoorMotion.Step( _door, ref _frac, ref _speed, _wantOpen ? MaxFrac : 0, Time.Delta );
		if ( _frac < MaxFrac ) _fullyOpen = 0;

		// The noise of setting off one way or the other, and of arriving.
		bool moving = _frac != before;
		int heading = !moving ? 0 : _frac > before ? 1 : -1;
		if ( heading != 0 && heading != _heading ) Sound( heading > 0 ? OpeningSounds : ClosingSounds );
		if ( heading == 0 && _heading != 0 ) Sound( new[] { _frac > 0 ? OpenedSound : ClosedSound } );
		_heading = heading;
		if ( !moving ) return;

		if ( Swings )
		{
			var turn = Rotation.FromAxis( Axis, Sign * _frac );
			WorldPosition = Hinge + turn * (_closedPosition - Hinge);
			WorldRotation = turn * _closedRotation;
		}
		else
		{
			WorldPosition = _closedPosition + Travel * _frac;
		}
	}
}

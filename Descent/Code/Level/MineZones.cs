using System;

namespace Descent;

public sealed partial class DescentLevel
{
	public event Action<int> GeneratorTriggered;
	public event Action<bool> ExitTriggered;
	public MineResult? Result { get; private set; }
	internal RetailMine.Tunnel? ExitTunnel { get; private set; }
	internal MineExterior Exterior { get; private set; }
	public int CameraTransitionSegment => ExitTunnel?.Transition ?? -1;
	public int ExteriorSegment => ExitTunnel?.Last ?? -1;
	MineEscape _escape;
	public EscapePhase ExitPhase => _escape?.Phase ?? EscapePhase.None;
	public event Action<MineResult> LevelCompleted;

	public bool TryGetExitView( out Transform pilot, out Transform camera )
	{
		pilot = camera = default;
		if ( _escape == null ) return false;
		Transform Pose( RetailMine.Point p, RetailMine.Attitude a ) => new( WorldTransform.PointToWorld( p.Position ),
			WorldRotation * Rotation.LookAt( a.Forward.Direction, a.Up.Direction ) );
		pilot = Pose( _escape.Pilot.Position, _escape.Pilot.Orientation );
		camera = Pose( _escape.Eye, _escape.View );
		return true;
	}

	MineEscape CreateTunnel( PyroGX ship, int segment, RetailMine.Tunnel tunnel )
	{
		Exterior ??= GameMount.Current.ReadExterior( LevelNumber, TotalChaos );
		if ( Exterior == null ) return null;
		RetailMine.Point Axis( Vector3 v ) => RetailMine.Point.FromWorldAxes( (WorldRotation.Inverse * v) * 65536 );
		var orientation = new RetailMine.Attitude( Axis( ship.WorldRotation.Right ), Axis( ship.WorldRotation.Up ), Axis( ship.WorldRotation.Forward ) );
		if ( ship.ExitWalker.IsValid() )
		{
			var forward = Mine.Center( segment, tunnel.FirstSide ) - Mine.Center( segment );
			return new( Mine, tunnel, Exterior, segment, ship.FootPoint, RetailMine.Attitude.Look( forward, Axis( Vector3.Up ) ), 0 ) { Walking = true };
		}
		return new( Mine, tunnel, Exterior, segment, LocalPoint( ship.WorldPosition ), orientation,
			(int)(ship.MineRadius * 65536 / PolyModelLoader.UnitScale) );
	}

	void BeginTunnel( PyroGX ship, int segment, RetailMine.Tunnel tunnel )
	{
		_escape = CreateTunnel( ship, segment, tunnel );
		if ( _escape == null ) return;
		_escapingShip = ship;
		HideSoloHud();
		ship.BeginEscape( this );
		_materials.Flash( 65536, 0 );
		if ( Music ) _root.GetComponent<DescentMusic>()?.Play( 2, false );
	}

	internal int Lives( PyroGX ship, bool multi ) => _initialLives + (ship.IsValid() ? ship.ExtraLives : 0)
		+ (multi ? 0 : (_priorScore + MapScore) / 50000 - _priorScore / 50000);

	void ResolveExit( PyroGX ship, bool secret, bool died )
	{
		bool multi = TotalChaos || (Networking.IsActive && Connection.All.Count > 1);
		int lives = Lives( ship, multi );
		Result = TotalChaos ? TotalChaosMission.Result( LevelNumber, died, lives, MapScore ) :
			MineResult.Resolve( LevelNumber, secret, died, Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 ),
			MapScore, _priorScore, ship.IsValid() ? ship.Shields : 0, ship.IsValid() ? ship.Energy : 0,
			HostagesOnBoard, HostagesTotal, lives, multi );
		if ( died ) HostagesOnBoard = 0;
	}
	struct TriggerState { internal int Flags, Time; }
	TriggerState[] _triggers;

	void ResetTriggers()
	{
		_triggers = new TriggerState[Mine.Triggers.Length];
		for ( int i = 0; i < _triggers.Length; i++ )
		{
			var source = Mine.Triggers.Span[i];
			_triggers[i] = new() { Flags = source.Flags, Time = source.Time };
		}
	}

	void TickTriggers( int delta )
	{
		for ( int i = 0; i < _triggers.Length; i++ )
			if ( _triggers[i].Time >= 0 ) _triggers[i].Time -= delta;
	}

	// SWITCH.C check_trigger_sub is called on crossing from the previous segment.
	internal void Cross( int wall, PyroGX ship, int segment, RetailMine.Point motion )
	{
		if ( wall < 0 ) return;
		int index = Mine.Walls.Span[wall].Trigger;
		if ( index < 0 ) return;
		var trigger = Mine.Triggers.Span[index];
		// SWITCH.C clears TRIGGER_ON after a one-shot. check_trigger_sub itself
		// dispatches by action flags and does not test that bit on entry.
		int flags = _triggers[index].Flags;
		ship.Drain( flags & 2, trigger.Value / 65536f );
		if ( (flags & (8 | 256)) != 0 && Result == null && ship.Shields >= 0 )
		{
			bool secret = (flags & 256) != 0;
			if ( RoundMode )
			{
				var tunnel = secret ? null : Mine.FindTunnel( segment, motion );
				PlayerExit( ship, secret, false, tunnel is { } exit ? CreateTunnel( ship, segment, exit ) : null );
				ExitTriggered?.Invoke( secret );
				return;
			}
			if ( !secret )
			{
				ExitTunnel = Mine.FindTunnel( segment, motion );
				if ( ExitTunnel is { } path ) BeginTunnel( ship, segment, path );
			}
			ResolveExit( ship, secret, false );
			ExitTriggered?.Invoke( secret );
			if ( _escape == null && Result is { } result ) FinishLevel( result );
			return;
		}
		ship.Drain( flags & 4, trigger.Value / 65536f );
		foreach ( var link in trigger.Targets.Span )
		{
			if ( (flags & 64) != 0 ) TriggerGenerator( link.Segment, ship );
			if ( (flags & (1 | 128 | 512)) == 0 ) continue;
			int target = WallIndex( link.Segment, link.Side );
			if ( (flags & 1) != 0 ) Walls.Toggle( target );
			if ( (flags & (128 | 512)) != 0 && target >= 0 )
			{
				int opposite = WallIndex( Neighbor( link.Segment, link.Side ), ConnectedSide( link.Segment, link.Side ) );
				if ( (flags & 128) != 0 ) { Walls.States[target].Flags |= 32; Walls.States[opposite].Flags |= 32; }
				else { Walls.States[target].Flags &= ~32; Walls.States[opposite].Flags &= ~32; }
			}
		}
		if ( (flags & 32) == 0 ) return;
		_triggers[index].Flags &= ~16;
		var source = Mine.Walls.Span[wall];
		int reverse = ConnectedSide( source.Segment, source.Side );
		if ( reverse < 0 ) return;
		int back = WallIndex( Neighbor( source.Segment, source.Side ), reverse );
		if ( back >= 0 && Mine.Walls.Span[back].Trigger is int paired && paired >= 0 ) _triggers[paired].Flags &= ~16;
	}
}

public sealed partial class PyroGX
{
	int _segment = -1;
	DescentLevel _mineLevel;
	void VisitMine( float dt )
	{
		if ( !_mineLevel.IsValid() || (uint)_segment >= _mineLevel.SegmentCount || _mineLevel.Mine.SideMask( _mineLevel.LocalPoint( WorldPosition ), _segment ) != 0 )
		{
			_segment = -1;
			_mineLevel = null;
			foreach ( var level in Scene.GetAllComponents<DescentLevel>() )
			{
				if ( level.Mine == null ) continue;
				int current = level.FindSegment( WorldPosition );
				if ( current < 0 ) continue;
				_mineLevel = level;
				_segment = current;
				break;
			}
		}
		int keys = _segment >= 0 ? _mineLevel.Keys( _driver ) : 0;
		if ( HudKeys != keys ) HudKeys = keys;
		if ( _segment >= 0 && _mineLevel.Mine.Segments.Span[_segment].Special == 1 && Energy < 100 )
		{
			Energy = MathF.Min( 100, Energy + dt * 25 );
			// FUELCEN.C gives fuel every tick. Schedule the retail sample at
			// its PCM duration instead of stacking 64 voices per second.
			if ( _flightTicks >= _nextRefuelSound && Data is { } pig )
			{
				int index = pig.SoundIndex( 62 );
				if ( (uint)index < pig.Sounds.Count )
				{
					_nextRefuelSound = _flightTicks + RefuelTicks( pig.Sounds[index].Length );
					PlayRefuel();
				}
			}
		}
	}

	int _nextRefuelSound;
	SoundHandle _refuelVoice;
	internal static int RefuelTicks( int samples ) =>
		(int)((samples * (long)MineClock.Hz + 11024) / 11025);

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayRefuel()
	{
		if ( Application.IsHeadless || (_refuelVoice.IsValid() && _refuelVoice.IsPlaying) ) return;
		var pilot = GetOccupant();
		_refuelVoice = DescentLevel.LocalSample( 62, 0.5f, pilot.IsValid() && !pilot.IsProxy ? null : WorldPosition );
	}

	internal void Drain( int flags, float value )
	{
		if ( (flags & 2) != 0 ) Shields -= value;
		if ( (flags & 4) != 0 ) Energy -= value;
	}
}

using System;
using System.Collections.Generic;
using Sandbox;

namespace Source1.R5;

/// <summary>
/// 1:1 World's Edge moving train controller (matching Respawn's <c>sh_desertlands_train.gnut</c>).
/// Drives all 6 train cars along the closed <c>script_mover_train_node</c> track loop using exact tangent
/// circular arcs (<c>perfect_circular_rotation</c>), authentic speed/acceleration/braking physics
/// (<c>TRAIN_MAX_SPEED = 608</c>, <c>TRAIN_ACCEL = 16</c>, <c>TRAIN_CAR_OFFSET = 832</c>), station stops,
/// station elevator loot bins, interactive Car 0 emergency brake console, Miles train audio, and solid
/// player/prop carrying across curves and elevation changes.
/// </summary>
[Title( "Apex Moving Train" ), Category( "Source 1" )]
public sealed class ApexTrainController : Component
{
	public enum TrainState
	{
		Accelerating,
		Cruising,
		Decelerating,
		StoppedAtStation,
		AboutToLeaveStation,
		EmergencyStopped,
	}

	[Property] public List<Vector3> NodePositions { get; set; } = [];
	[Property] public List<bool> NodeCircular { get; set; } = [];
	[Property] public List<bool> NodeIsStation { get; set; } = [];
	[Property] public List<string> NodeStationNames { get; set; } = [];
	[Property] public List<GameObject> Cars { get; set; } = [];
	[Property] public GameObject StopPanel { get; set; }

	[Property] public float CarSpacing { get; set; } = 832f;
	[Property] public float MaxSpeed { get; set; } = 608f;
	[Property] public float Acceleration { get; set; } = 16f;
	[Property] public float StationWaitDuration { get; set; } = 22f;
	[Property] public float LeaveWarningBuffer { get; set; } = 5f;
	[Property] public float ManualStopDelay { get; set; } = 8f;
	[Property] public float EmergencyStopDuration { get; set; } = 45f;

	public TrainState State { get; private set; } = TrainState.StoppedAtStation;
	public float CurrentSpeed { get; private set; }
	public bool EmergencyBrakeEngaged { get; private set; }
	public string CurrentStationName { get; private set; } = "";

	private readonly struct TrackSegment
	{
		public Vector3 P0 { get; init; }
		public Vector3 P1 { get; init; }
		public float StartDist { get; init; }
		public float Length { get; init; }
		public bool IsArc { get; init; }
		public Vector2 ArcCenter { get; init; }
		public float ArcRadius { get; init; }
		public float ArcStartAngle { get; init; }
		public float ArcSweep { get; init; }
		public float ArcSign { get; init; }
		public float HorizLength { get; init; }
	}

	private readonly struct StationStop
	{
		public float Distance { get; init; }
		public string Name { get; init; }
	}

	private TrackSegment[] _segments = [];
	private StationStop[] _stations = [];
	private float _totalLength;
	private float _headDistance;
	private int _nextStationIndex;
	private float _stateTimer;
	private bool _playedDecelSound;
	private bool _playedStopSound;
	private bool _initialized;

	private Transform[] _prevCarTransforms = [];
	private readonly List<SoundHandle> _engineSounds = [];
	private readonly List<SoundHandle> _accelSounds = [];
	private readonly List<SoundHandle> _brakeSounds = [];
	private List<ApexTrainStationBin> _stationBins;

	private const float BogieHalfSpan = 280f;

	protected override void OnStart()
	{
		if ( _initialized )
			return;
		_initialized = true;

		if ( NodePositions is null || NodePositions.Count < 2 || Cars is null || Cars.Count == 0 )
		{
			Enabled = false;
			return;
		}

		BuildTrackCurve();
		if ( _totalLength < 100f )
		{
			Enabled = false;
			return;
		}

		_prevCarTransforms = new Transform[Cars.Count];
		_stationBins = Scene?.GetAllComponents<ApexTrainStationBin>().ToList() ?? [];

		// Start cleanly at the first station (Capitol City) in AboutToLeaveStation so the train blows its horn
		// and departs right away after map load, letting players immediately see and board a live moving train!
		_nextStationIndex = _stations.Length > 0 ? 0 : -1;
		_headDistance = _stations.Length > 0 ? _stations[0].Distance : 0f;
		CurrentStationName = _stations.Length > 0 ? _stations[0].Name : "";
		CurrentSpeed = 0f;
		State = TrainState.AboutToLeaveStation;
		_stateTimer = MathF.Min( LeaveWarningBuffer, 3.5f );
		SetStopPanelSkin( 1 );

		PlaceCars( carryEntities: false );

		ApexMilesPlayer.Preload(
		[
			"Vehicles_Train_Horn",
			"vehicles_train_start_accelerate",
			"vehicles_train_braking",
			"vehicles_Train_Engine_Stop",
			"Survival_Train_EmergencyPanel_Activate",
			"Vehicles_Train_ExteriorEngine_Back",
			"Vehicles_Train_Exterior_Wind",
			"LootBin_TrainStation_Raise",
			"LootBin_TrainStation_Lower",
		] );
	}

	protected override void OnDestroy()
	{
		StopHandles( _engineSounds );
		StopHandles( _accelSounds );
		StopHandles( _brakeSounds );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_initialized || _totalLength < 100f || Cars.Count == 0 )
			return;

		var dt = Time.Delta;
		if ( dt <= 0f )
			return;

		UpdateStateMachine( dt );

		if ( CurrentSpeed > 0.01f )
		{
			_headDistance = WrapDistance( _headDistance + CurrentSpeed * dt );
			PlaceCars( carryEntities: true );
		}

		UpdateEngineAudio();
	}

	public bool CanPressStopPanel() =>
		State == TrainState.Cruising || State == TrainState.EmergencyStopped;

	public string GetStopPanelTooltip() => State switch
	{
		TrainState.Cruising => "Engage Emergency Brake",
		TrainState.EmergencyStopped => "Resume Train",
		TrainState.Accelerating => "Train Accelerating...",
		TrainState.Decelerating => "Train Braking...",
		TrainState.StoppedAtStation => "Stopped at Station",
		TrainState.AboutToLeaveStation => "Departing Station...",
		_ => "Train Console",
	};

	public bool TryActivateStopPanel()
	{
		if ( State == TrainState.Cruising )
		{
			EmergencyBrakeEngaged = true;
			State = TrainState.Decelerating;
			_stateTimer = 0f;
			_playedDecelSound = false;
			_playedStopSound = false;
			SetStopPanelSkin( 1 );
			PlaySoundOnPanel( "Survival_Train_EmergencyPanel_Activate" );
			PlaySoundOnLead( "Vehicles_Train_Horn", 0.9f );
			StopHandles( _accelSounds );
			StartLoopOrOneShot( _brakeSounds, "vehicles_train_braking", 0.85f );
			_playedDecelSound = true;
			return true;
		}

		if ( State == TrainState.EmergencyStopped )
		{
			EmergencyBrakeEngaged = false;
			PlaySoundOnPanel( "Survival_Train_EmergencyPanel_Activate" );
			BeginAccelerating( advanceToNextStation: false );
			return true;
		}

		PlaySoundOnPanel( "UI_InGame_Inventory_Select", 0.55f );
		return false;
	}

	private void UpdateStateMachine( float dt )
	{
		switch ( State )
		{
			case TrainState.AboutToLeaveStation:
				_stateTimer -= dt;
				if ( _stateTimer <= 0f )
					BeginAccelerating( advanceToNextStation: true );
				break;

			case TrainState.Accelerating:
				_stateTimer += dt;
				CurrentSpeed = MathF.Min( MaxSpeed, CurrentSpeed + Acceleration * dt );

				if ( CheckStationBrakingTrigger() )
					break;

				if ( _stateTimer >= ManualStopDelay || CurrentSpeed >= MaxSpeed - 0.5f )
				{
					State = TrainState.Cruising;
					SetStopPanelSkin( 0 );
				}
				break;

			case TrainState.Cruising:
				CurrentSpeed = MathF.Min( MaxSpeed, CurrentSpeed + Acceleration * dt );
				CheckStationBrakingTrigger();
				break;

			case TrainState.Decelerating:
				if ( EmergencyBrakeEngaged )
				{
					// Emergency brake decelerates crisply at 2.2x normal rate so players stop quickly where they pressed E.
					var decel = Acceleration * 2.2f;
					CurrentSpeed = MathF.Max( 0f, CurrentSpeed - decel * dt );
					if ( !_playedStopSound && CurrentSpeed <= decel * 2.5f )
					{
						_playedStopSound = true;
						PlaySoundOnLead( "vehicles_Train_Engine_Stop", 0.85f );
					}
					if ( CurrentSpeed <= 0.1f )
					{
						CurrentSpeed = 0f;
						State = TrainState.EmergencyStopped;
						_stateTimer = EmergencyStopDuration;
						StopHandles( _brakeSounds );
						SetStopPanelSkin( 0 );
					}
				}
				else
				{
					var distToStation = _nextStationIndex >= 0
						? ForwardDistance( _headDistance, _stations[_nextStationIndex].Distance )
						: 0f;

					if ( distToStation <= 8f || CurrentSpeed <= 2f )
					{
						if ( _nextStationIndex >= 0 )
							_headDistance = _stations[_nextStationIndex].Distance;
						CurrentSpeed = 0f;
						PlaceCars( carryEntities: true );
						EnterStoppedAtStation();
						break;
					}

					// Exact kinematic deceleration a = v^2 / (2 * d) so Car 0 comes to a velvet-smooth stop right on the station node.
					var requiredDecel = Math.Clamp( (CurrentSpeed * CurrentSpeed) / (2f * MathF.Max( 4f, distToStation )), Acceleration * 0.5f, Acceleration * 3.5f );
					CurrentSpeed = MathF.Max( 0f, CurrentSpeed - requiredDecel * dt );

					if ( !_playedDecelSound && CurrentSpeed <= Acceleration * 15f )
					{
						_playedDecelSound = true;
						StopHandles( _accelSounds );
						StartLoopOrOneShot( _brakeSounds, "vehicles_train_braking", 0.85f );
					}
					if ( !_playedStopSound && CurrentSpeed <= Acceleration * 3f )
					{
						_playedStopSound = true;
						PlaySoundOnLead( "vehicles_Train_Engine_Stop", 0.9f );
					}
				}
				break;

			case TrainState.StoppedAtStation:
				_stateTimer -= dt;
				if ( _stateTimer <= LeaveWarningBuffer )
				{
					State = TrainState.AboutToLeaveStation;
					PlaySoundOnLead( "Vehicles_Train_Horn", 1.0f );
					TriggerStationBins( CurrentStationName, rise: false );
				}
				break;

			case TrainState.EmergencyStopped:
				_stateTimer -= dt;
				if ( _stateTimer <= 0f )
				{
					EmergencyBrakeEngaged = false;
					BeginAccelerating( advanceToNextStation: false );
				}
				break;
		}
	}

	private void BeginAccelerating( bool advanceToNextStation )
	{
		if ( advanceToNextStation && _stations.Length > 0 )
			_nextStationIndex = (_nextStationIndex + 1) % _stations.Length;

		State = TrainState.Accelerating;
		_stateTimer = 0f;
		_playedDecelSound = false;
		_playedStopSound = false;
		SetStopPanelSkin( 1 );
		StopHandles( _brakeSounds );
		StartLoopOrOneShot( _accelSounds, "vehicles_train_start_accelerate", 0.85f );
	}

	private bool CheckStationBrakingTrigger()
	{
		if ( _nextStationIndex < 0 || _stations.Length == 0 )
			return false;

		var distToStation = ForwardDistance( _headDistance, _stations[_nextStationIndex].Distance );
		var brakeDist = (CurrentSpeed * CurrentSpeed) / (2f * MathF.Max( 1f, Acceleration ));
		if ( distToStation <= brakeDist + 48f && distToStation < _totalLength * 0.5f )
		{
			State = TrainState.Decelerating;
			_stateTimer = 0f;
			_playedDecelSound = false;
			_playedStopSound = false;
			SetStopPanelSkin( 1 );
			PlaySoundOnLead( "Vehicles_Train_Horn", 0.95f );
			return true;
		}
		return false;
	}

	private void EnterStoppedAtStation()
	{
		State = TrainState.StoppedAtStation;
		_stateTimer = MathF.Max( LeaveWarningBuffer + 2f, StationWaitDuration );
		CurrentStationName = _nextStationIndex >= 0 ? _stations[_nextStationIndex].Name : "";
		StopHandles( _brakeSounds );
		StopHandles( _accelSounds );
		SetStopPanelSkin( 1 );
		TriggerStationBins( CurrentStationName, rise: true );
	}

	private void TriggerStationBins( string stationName, bool rise )
	{
		if ( string.IsNullOrEmpty( stationName ) || _stationBins is null )
			return;
		foreach ( var bin in _stationBins )
		{
			if ( !bin.IsValid() ) continue;
			if ( string.Equals( bin.StationName, stationName, StringComparison.OrdinalIgnoreCase ) )
				bin.SetRaised( rise );
		}
	}

	private void SetStopPanelSkin( int skin )
	{
		if ( !StopPanel.IsValid() ) return;
		if ( StopPanel.GetComponent<ModelRenderer>() is { } mr )
			mr.MaterialGroup = skin > 0 ? $"Skin {skin}" : "";
	}

	private void PlaceCars( bool carryEntities )
	{
		HashSet<Rigidbody> carriedBodies = carryEntities ? [] : null;
		for ( var i = 0; i < Cars.Count; i++ )
		{
			var car = Cars[i];
			if ( !car.IsValid() ) continue;

			var carDist = WrapDistance( _headDistance - i * CarSpacing );
			var (nextPos, nextRot) = EvaluateTrackTransform( carDist );
			var prev = _prevCarTransforms[i];
			var next = new Transform( nextPos, nextRot );

			car.WorldPosition = nextPos;
			car.WorldRotation = nextRot;
			_prevCarTransforms[i] = next;

			if ( carryEntities && prev.Rotation != default )
				CarryPropsOnCar( car, prev, next, carriedBodies );
		}
	}

	private void CarryPropsOnCar( GameObject car, Transform prev, Transform next, HashSet<Rigidbody> carriedBodies )
	{
		if ( Scene is null ) return;

		var moveDelta = next.Position - prev.Position;
		if ( moveDelta.LengthSquared < 1e-6f && MathF.Abs( (next.Rotation * prev.Rotation.Inverse).Angles().yaw ) < 1e-4f )
			return;

		var deltaYaw = (next.Rotation * prev.Rotation.Inverse).Angles().yaw;

		// Note: Sandbox.PlayerController natively tracks moving non-static GroundObjects via localGroundTransform,
		// UpdateGroundVelocity, and UpdateGroundEyeRotation — manually adding moveDelta to players double-carries them
		// at 2x train speed! Only carry loose dynamic Rigidbody props/items resting on the train deck here.
		var halfLen = MathF.Min( 410f, CarSpacing * 0.49f );
		foreach ( var rb in Scene.GetAllComponents<Rigidbody>() )
		{
			if ( !rb.IsValid() || !rb.MotionEnabled ) continue;
			if ( carriedBodies is not null && carriedBodies.Contains( rb ) ) continue;
			var rbGo = rb.GameObject;
			if ( rbGo == car || rbGo.IsDescendant( car ) ) continue;
			if ( rbGo.Components.Get<PlayerController>() is not null ) continue;

			var local = prev.PointToLocal( rb.WorldPosition );
			if ( MathF.Abs( local.x ) > halfLen || MathF.Abs( local.y ) > 180f || local.z < -40f || local.z > 290f )
				continue;

			carriedBodies?.Add( rb );
			var newWorld = next.PointToWorld( local );
			rb.WorldPosition += newWorld - rb.WorldPosition;
			if ( MathF.Abs( deltaYaw ) > 1e-4f )
				rb.WorldRotation = Rotation.FromYaw( deltaYaw ) * rb.WorldRotation;
		}
	}

	private void BuildTrackCurve()
	{
		var n = NodePositions.Count;
		var circ = new bool[n];
		for ( var i = 0; i < n; i++ )
			circ[i] = i < NodeCircular.Count && NodeCircular[i];

		// Find a non-circular straight segment to seed exact initial tangent direction.
		var seedIdx = 0;
		for ( var i = 0; i < n; i++ )
		{
			if ( !circ[i] )
			{
				var d = (NodePositions[(i + 1) % n] - NodePositions[i]).WithZ( 0 );
				if ( d.LengthSquared > 100f )
				{
					seedIdx = i;
					break;
				}
			}
		}

		var segs = new TrackSegment[n];
		var curTan = new Vector2( 1f, 0f );
		{
			var d = NodePositions[(seedIdx + 1) % n] - NodePositions[seedIdx];
			var h = new Vector2( d.x, d.y );
			if ( h.LengthSquared > 1e-4f )
				curTan = h.Normal;
		}

		// First pass: construct segment geometry in loop order starting from seedIdx so every arc inherits exact incoming tangent.
		var rawSegs = new TrackSegment[n];
		for ( var step = 0; step < n; step++ )
		{
			var i = (seedIdx + step) % n;
			var p0 = NodePositions[i];
			var p1 = NodePositions[(i + 1) % n];
			var d3 = p1 - p0;
			var d2 = new Vector2( d3.x, d3.y );
			var d2Len = d2.Length;

			if ( circ[i] && d2Len > 1f )
			{
				var nLeft = new Vector2( -curTan.y, curTan.x );
				var s = Vector2.Dot( d2, nLeft );
				if ( MathF.Abs( s ) > 1e-3f * d2Len )
				{
					var rSigned = d2.LengthSquared / (2f * s);
					var r = MathF.Abs( rSigned );
					var center = new Vector2( p0.x, p0.y ) + nLeft * rSigned;
					var a0 = MathF.Atan2( p0.y - center.y, p0.x - center.x );
					var a1 = MathF.Atan2( p1.y - center.y, p1.x - center.x );
					var da = a1 - a0;
					while ( da > MathF.PI ) da -= MathF.Tau;
					while ( da < -MathF.PI ) da += MathF.Tau;
					if ( rSigned > 0f && da < 0f ) da += MathF.Tau;
					if ( rSigned < 0f && da > 0f ) da -= MathF.Tau;

					var horizLen = r * MathF.Abs( da );
					var len3 = MathF.Sqrt( horizLen * horizLen + d3.z * d3.z );
					var sign = rSigned > 0f ? 1f : -1f;
					rawSegs[i] = new TrackSegment
					{
						P0 = p0,
						P1 = p1,
						Length = MathF.Max( 1f, len3 ),
						IsArc = true,
						ArcCenter = center,
						ArcRadius = r,
						ArcStartAngle = a0,
						ArcSweep = da,
						ArcSign = sign,
						HorizLength = MathF.Max( 1f, horizLen ),
					};
					curTan = new Vector2( -sign * MathF.Sin( a1 ), sign * MathF.Cos( a1 ) ).Normal;
					continue;
				}
			}

			rawSegs[i] = new TrackSegment
			{
				P0 = p0,
				P1 = p1,
				Length = MathF.Max( 1f, d3.Length ),
				IsArc = false,
				HorizLength = MathF.Max( 1f, d2Len ),
			};
			if ( d2Len > 1f )
				curTan = d2 / d2Len;
		}

		// Second pass: accumulate arc-length distances in original node index order (0..n-1) and collect deduplicated stations.
		var acc = 0f;
		var stationList = new List<StationStop>();
		for ( var i = 0; i < n; i++ )
		{
			segs[i] = rawSegs[i] with { StartDist = acc };
			if ( i < NodeIsStation.Count && NodeIsStation[i] )
			{
				var stName = i < NodeStationNames.Count ? (NodeStationNames[i] ?? "") : "";
				// Deduplicate twin station nodes (e.g. Capitol City has two nodes 1584u apart on the same platform).
				var tooClose = stationList.Count > 0
					&& string.Equals( stationList[^1].Name, stName, StringComparison.OrdinalIgnoreCase )
					&& (acc - stationList[^1].Distance) < 3000f;
				if ( !tooClose )
					stationList.Add( new StationStop { Distance = acc, Name = stName } );
			}
			acc += rawSegs[i].Length;
		}

		_segments = segs;
		_stations = stationList.ToArray();
		_totalLength = acc;
	}

	private float WrapDistance( float d )
	{
		if ( _totalLength <= 0f ) return 0f;
		d %= _totalLength;
		return d < 0f ? d + _totalLength : d;
	}

	private float ForwardDistance( float from, float to )
	{
		var d = to - from;
		if ( d < 0f ) d += _totalLength;
		return d;
	}

	private Vector3 EvaluatePosition( float dist )
	{
		dist = WrapDistance( dist );
		var lo = 0;
		var hi = _segments.Length - 1;
		while ( lo < hi )
		{
			var mid = (lo + hi + 1) >> 1;
			if ( _segments[mid].StartDist <= dist )
				lo = mid;
			else
				hi = mid - 1;
		}

		var seg = _segments[lo];
		var u = Math.Clamp( (dist - seg.StartDist) / seg.Length, 0f, 1f );
		if ( !seg.IsArc )
			return Vector3.Lerp( seg.P0, seg.P1, u );

		var ang = seg.ArcStartAngle + seg.ArcSweep * u;
		var x = seg.ArcCenter.x + seg.ArcRadius * MathF.Cos( ang );
		var y = seg.ArcCenter.y + seg.ArcRadius * MathF.Sin( ang );
		var z = seg.P0.z + (seg.P1.z - seg.P0.z) * u;
		return new Vector3( x, y, z );
	}

	private (Vector3 Position, Rotation Rotation) EvaluateTrackTransform( float dist )
	{
		var center = EvaluatePosition( dist );
		var front = EvaluatePosition( dist + BogieHalfSpan );
		var rear = EvaluatePosition( dist - BogieHalfSpan );
		var forward = front - rear;
		if ( forward.LengthSquared < 1e-4f )
			return (center, Rotation.Identity);
		// Train cars in the staging yard face +X (angles = 0 0 0), matching Rotation.LookAt(+X, +Z) = Identity.
		return (center, Rotation.LookAt( forward.Normal, Vector3.Up ));
	}

	private void UpdateEngineAudio()
	{
		if ( Application.IsDedicatedServer || Cars.Count == 0 || !Cars[0].IsValid() )
			return;

		var moving = CurrentSpeed > 12f;
		if ( moving && _engineSounds.Count == 0 )
		{
			var h = ApexMilesPlayer.Play( "Vehicles_Train_ExteriorEngine_Back", Cars[0], world: true, volume: 0.75f, pitch: 1f, loop: true, stillActive: () => this.IsValid() && CurrentSpeed > 8f );
			_engineSounds.AddRange( h );
		}
		else if ( !moving && _engineSounds.Count > 0 )
		{
			StopHandles( _engineSounds );
		}

		if ( _engineSounds.Count > 0 )
		{
			var speedFrac = Math.Clamp( CurrentSpeed / MathF.Max( 1f, MaxSpeed ), 0f, 1f );
			var pos = Cars[0].WorldPosition;
			for ( var i = _engineSounds.Count - 1; i >= 0; i-- )
			{
				var h = _engineSounds[i];
				if ( h is null || !h.IsPlaying )
				{
					_engineSounds.RemoveAt( i );
					continue;
				}
				h.Position = pos;
				h.Pitch = 0.72f + speedFrac * 0.42f;
				h.Volume = 0.25f + speedFrac * 0.65f;
			}
		}

		UpdateFollowHandles( _accelSounds );
		UpdateFollowHandles( _brakeSounds );
	}

	private void UpdateFollowHandles( List<SoundHandle> handles )
	{
		if ( handles.Count == 0 || Cars.Count == 0 || !Cars[0].IsValid() ) return;
		var pos = Cars[0].WorldPosition;
		for ( var i = handles.Count - 1; i >= 0; i-- )
		{
			var h = handles[i];
			if ( h is null || !h.IsPlaying )
				handles.RemoveAt( i );
			else
				h.Position = pos;
		}
	}

	private void StartLoopOrOneShot( List<SoundHandle> bucket, string evt, float volume )
	{
		StopHandles( bucket );
		if ( Cars.Count == 0 || !Cars[0].IsValid() ) return;
		var h = ApexMilesPlayer.Play( evt, Cars[0], world: true, volume: volume );
		bucket.AddRange( h );
	}

	private void PlaySoundOnLead( string evt, float volume )
	{
		if ( Cars.Count > 0 && Cars[0].IsValid() )
			ApexMilesPlayer.PlayAt( evt, Cars[0].WorldPosition, volume );
	}

	private void PlaySoundOnPanel( string evt, float volume = 0.9f )
	{
		var pos = StopPanel.IsValid() ? StopPanel.WorldPosition : (Cars.Count > 0 && Cars[0].IsValid() ? Cars[0].WorldPosition : WorldPosition);
		ApexMilesPlayer.PlayAt( evt, pos, volume );
	}

	private static void StopHandles( List<SoundHandle> handles )
	{
		foreach ( var h in handles )
		{
			if ( h is not null && h.IsPlaying )
				h.Stop( 0.25f );
		}
		handles.Clear();
	}
}

/// <summary>
/// Interactive emergency brake / resume console mounted inside Car 0 of the World's Edge train
/// (<c>train_stop_panel</c> in <c>sh_desertlands_train.gnut</c>).
/// </summary>
[Title( "Apex Train Stop Panel" ), Category( "Source 1" )]
public sealed class ApexTrainStopPanel : Component, Component.IPressable
{
	[Property] public ApexTrainController Train { get; set; }

	private TimeSince _sincePress = 1f;

	bool IPressable.CanPress( IPressable.Event e ) =>
		Train.IsValid() && _sincePress > 0.35f;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		Train.IsValid()
			? new( Train.GetStopPanelTooltip(), Train.CanPressStopPanel() ? "train" : "block", null )
			: null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !Train.IsValid() || _sincePress <= 0.35f )
			return false;
		_sincePress = 0;
		return Train.TryActivateStopPanel();
	}
}

/// <summary>
/// Train station elevator loot bin (<c>train_station_bin_mover</c>) that rises <c>82u</c> out of the station
/// platform floor when the World's Edge train arrives and lowers back down when it departs.
/// </summary>
[Title( "Apex Train Station Bin" ), Category( "Source 1" )]
public sealed class ApexTrainStationBin : Component
{
	[Property] public string StationName { get; set; } = "";
	[Property] public Vector3 StartOrigin { get; set; }
	[Property] public float RiseHeight { get; set; } = 82f;
	[Property] public float MoveDuration { get; set; } = 5.5f;

	private float _frac;
	private float _targetFrac;

	protected override void OnStart()
	{
		if ( StartOrigin == Vector3.Zero )
			StartOrigin = WorldPosition;
		WorldPosition = StartOrigin;
	}

	public void SetRaised( bool raised )
	{
		var next = raised ? 1f : 0f;
		if ( MathF.Abs( next - _targetFrac ) < 0.01f )
			return;
		_targetFrac = next;
		ApexMilesPlayer.PlayAt( raised ? "LootBin_TrainStation_Raise" : "LootBin_TrainStation_Lower", StartOrigin + Vector3.Up * 160f, 0.85f );
	}

	protected override void OnFixedUpdate()
	{
		if ( MathF.Abs( _frac - _targetFrac ) < 0.0005f )
			return;
		var step = Time.Delta / MathF.Max( 0.5f, MoveDuration );
		_frac = _frac < _targetFrac ? MathF.Min( _targetFrac, _frac + step ) : MathF.Max( _targetFrac, _frac - step );
		// Smoothstep easing matching Respawn's NonPhysicsMoveTo ease-in/out!
		var eased = _frac * _frac * (3f - 2f * _frac);
		WorldPosition = StartOrigin + Vector3.Up * (RiseHeight * eased);
	}
}

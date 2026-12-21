using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Source1.R5;

/// <summary>
/// Authentic Apex Legends flying Supply Ship (Hovertank) controller.
/// Flies along a closed arc-length-parameterized centripetal Catmull-Rom aerial spline with kinematic
/// acceleration/deceleration, damped banking roll and climb/flare pitch, quintic S-curve vertical
/// docking/liftoff, real 4-engine thruster VFX (<c>P_veh_hovertank_jet_main</c> + <c>P_veh_hovertank_afterburn</c>)
/// locked to <c>ENGINE_LF/LB/RF/RB</c>, articulated nacelle animations, layered Miles engine/thruster audio,
/// and deployable rideable boarding ziplines from <c>ZIPLINE_L/R/B</c> while docked.
/// </summary>
[Title( "Apex Supply Ship" ), Category( "Source 1" )]
public sealed class ApexSupplyShipController : Component
{
	public enum ShipState
	{
		Flying,
		Descending,
		Docked,
		Ascending,
	}

	[Property] public List<Vector3> Waypoints { get; set; } = [];
	[Property] public List<float> WaypointYaws { get; set; } = [];
	/// <summary>Optional landing Z below each waypoint (NaN = fly-through waypoint, finite = descend &amp; dock there).</summary>
	[Property] public List<float> LandingHeights { get; set; } = [];
	/// <summary>Optional ground anchor points for deployable boarding ziplines at each docking waypoint.</summary>
	public List<List<Vector3>> WaypointZiplineAnchors { get; set; } = [];

	[Property] public float CruiseSpeed { get; set; } = 380f;
	[Property] public float ApproachSpeed { get; set; } = 520f;
	[Property] public float VerticalSpeed { get; set; } = 165f;
	[Property] public float DockDuration { get; set; } = 26f;
	/// <summary>When true, probes world terrain/mountain heights along the entire route and landing footprints so the ship never clips cliffs or buildings.</summary>
	[Property] public bool AutoClearTerrain { get; set; }

	public ShipState State { get; private set; } = ShipState.Flying;
	public float CurrentSpeed { get; private set; }

	// Closed centripetal Catmull-Rom spline table
	private readonly List<Vector3> _splinePoints = [];
	private readonly List<float> _splineCumLen = [];
	private float[] _waypointArcDist = [];
	private float _totalSplineLen;
	private float _arcDist;

	// Flight kinematics & orientation smoothing
	private int _nextWpIndex;
	private float _stateTimer;
	private float _currentYaw;
	private float _yawVelocity;
	private float _currentRoll;
	private float _currentPitch;
	private float _thrustIntensity = 1f;
	private float _cruiseZ;
	private float _dockBaseZ;
	private float _vertStartZ;
	private float _vertTargetZ;
	private float _vertElapsed;
	private float _vertDuration = 8f;
	private Vector3 _dockXY;
	private Vector3 _prevPos;
	private Rotation _prevRot;
	private TimeSince _sinceHardTurnSound = 10f;
	private bool _initialized;

	// Skinned thruster chassis + nacelle animation
	private SkinnedModelRenderer _skinned;
	private AnimationPlayer _animPlayer;
	private string _fwdPoseClip;
	private string _idlePoseClip;
	private string _activeClip;
	private bool _clipsChecked;

	// 4 real engine attachments: ENGINE_LF, ENGINE_LB, ENGINE_RF, ENGINE_RB
	private static readonly (string Name, Vector3 FallbackLocal, Rotation FallbackRot)[] EngineSpecs =
	[
		("ENGINE_LF", new Vector3( 360f,  520f, -155f ), Rotation.FromPitch( 90f )),
		("ENGINE_LB", new Vector3( -360f, 520f, -155f ), Rotation.FromPitch( 90f )),
		("ENGINE_RF", new Vector3( 360f, -520f, -155f ), Rotation.FromPitch( 90f )),
		("ENGINE_RB", new Vector3( -360f,-520f, -155f ), Rotation.FromPitch( 90f )),
	];

	private static readonly (string Name, Vector3 FallbackLocal, Vector3 OutwardLocal)[] ZiplineMounts =
	[
		("ZIPLINE_L", new Vector3( -13.4f, -456.7f, 40.9f ), new Vector3( 0f, -1f, 0f )),
		("ZIPLINE_R", new Vector3( -100.8f, 478.7f, 40.9f ), new Vector3( 0f,  1f, 0f )),
		("ZIPLINE_B", new Vector3( -667.7f, 0f,     75.6f ), new Vector3( -1f, 0f, 0f )),
	];

	private sealed class EngineSlot
	{
		public string AttachName;
		public Vector3 FallbackLocal;
		public Rotation FallbackRot;
		public GameObject Anchor;
		public ApexVfxPlayer MainJet;
		public ApexVfxPlayer Afterburner;
	}

	private readonly List<EngineSlot> _engines = [];
	private readonly List<PointLight> _engineLights = [];
	private bool _vfxBuilt;
	private bool _afterburnActive = true;

	// Deployable boarding ziplines active while docked
	private GameObject _boardingZiplinesRoot;

	// Layered Miles audio handles
	private readonly List<SoundHandle> _engineSounds = [];
	private readonly List<SoundHandle> _thrusterSounds = [];

	private const float FlightAccel = 88f;
	private const float FlightDecel = 96f;
	private const float MaxBankDegrees = 10.5f;
	private const float MaxPitchDegrees = 6.5f;

	protected override void OnStart()
	{
		if ( _initialized ) return;
		_initialized = true;
		if ( Waypoints is null || Waypoints.Count < 2 )
		{
			Enabled = false;
			return;
		}

		if ( AutoClearTerrain )
			EnforceWaypointTerrainClearance();

		BuildSpline();

		if ( AutoClearTerrain )
			EnforceSplineTerrainClearance();

		// Start already smoothly cruising along the aerial spline so the ship looks alive immediately on map load
		_arcDist = 0f;
		_nextWpIndex = 1 % Waypoints.Count;
		WorldPosition = SampleSplinePosition( 0f );
		var startTan = SampleSplineTangent( 0f ).WithZ( 0 );
		_currentYaw = startTan.LengthSquared > 1e-4f
			? MathF.Atan2( startTan.y, startTan.x ) * (180f / MathF.PI)
			: (WaypointYaws.Count > 0 ? WaypointYaws[0] : 0f);
		WorldRotation = Rotation.FromYaw( _currentYaw );
		CurrentSpeed = CruiseSpeed * 0.85f;
		_prevPos = WorldPosition;
		_prevRot = WorldRotation;
		State = ShipState.Flying;

		_skinned = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		EnsureAnimClips();
		EnsureThrusterVfx();

		ApexMilesPlayer.Preload(
		[
			"HoverTank_Mvmt_Engine_Survival",
			"HoverTank_Mvmt_Thrusters_Survival",
			"HoverTank_Mvmt_ThrusterStart_Survival",
			"HoverTank_Mvmt_ThrusterStop",
			"HoverTank_Mvmt_HardTurn",
		] );
	}

	private bool ProbeFootprintElevation( float x, float y, float radius, out float maxZ, out float minZ )
	{
		maxZ = float.NegativeInfinity;
		minZ = float.PositiveInfinity;
		if ( !Scene.IsValid() ) return false;

		var diag = radius * 0.707f;
		ReadOnlySpan<Vector2> offsets =
		[
			new( 0f, 0f ),
			new( radius, 0f ), new( -radius, 0f ),
			new( 0f, radius ), new( 0f, -radius ),
			new( diag, diag ), new( -diag, diag ),
			new( diag, -diag ), new( -diag, -diag ),
		];

		var hits = 0;
		for ( var i = 0; i < offsets.Length; i++ )
		{
			var start = new Vector3( x + offsets[i].x, y + offsets[i].y, 16000f );
			var end = new Vector3( start.x, start.y, -16000f );
			var tr = Scene.Trace.Ray( start, end )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "trigger", "skybox" )
				.Run();
			if ( !tr.Hit ) continue;
			hits++;
			if ( tr.EndPosition.z > maxZ ) maxZ = tr.EndPosition.z;
			if ( tr.EndPosition.z < minZ ) minZ = tr.EndPosition.z;
		}
		return hits > 0;
	}

	private void EnforceWaypointTerrainClearance()
	{
		for ( var i = 0; i < Waypoints.Count; i++ )
		{
			var wp = Waypoints[i];
			if ( !ProbeFootprintElevation( wp.x, wp.y, 950f, out var maxZ, out var minZ ) )
				continue;

			// Guarantee high aerial cruise clearance above any peak/tower in the waypoint footprint
			var safeCruiseZ = MathF.Max( wp.z, maxZ + 1750f );
			Waypoints[i] = wp.WithZ( safeCruiseZ );

			if ( i < LandingHeights.Count && float.IsFinite( LandingHeights[i] ) )
			{
				// Only dock over genuinely open-sky ground (never next to a sheer mountain wall or cliff!)
				if ( maxZ - minZ > 650f )
					LandingHeights[i] = float.NaN;
				else
					LandingHeights[i] = MathF.Min( safeCruiseZ - 500f, maxZ + 560f );
			}
		}
	}

	private void EnforceSplineTerrainClearance()
	{
		if ( _splinePoints.Count < 3 ) return;
		var count = _splinePoints.Count - 1; // last point equals point 0
		var requiredZ = new float[count];
		for ( var i = 0; i < count; i++ )
		{
			var p = _splinePoints[i];
			var req = p.z;
			if ( ProbeFootprintElevation( p.x, p.y, 920f, out var maxZ, out _ ) )
				req = MathF.Max( req, maxZ + 1300f );
			requiredZ[i] = req;
			_splinePoints[i] = p.WithZ( req );
		}

		// Smooth the elevated spline altitude gently over mountains while strictly preserving >= requiredZ clearance
		var smoothed = new float[count];
		for ( var pass = 0; pass < 4; pass++ )
		{
			for ( var i = 0; i < count; i++ )
			{
				var prev = _splinePoints[(i - 1 + count) % count].z;
				var cur = _splinePoints[i].z;
				var next = _splinePoints[(i + 1) % count].z;
				smoothed[i] = MathF.Max( requiredZ[i], prev * 0.25f + cur * 0.50f + next * 0.25f );
			}
			for ( var i = 0; i < count; i++ )
				_splinePoints[i] = _splinePoints[i].WithZ( smoothed[i] );
		}
		_splinePoints[count] = _splinePoints[0];

		// Recompute exact cumulative arc lengths and waypoint arc positions
		const int Subdivs = 28;
		var cum = 0f;
		_splineCumLen[0] = 0f;
		for ( var i = 1; i < _splinePoints.Count; i++ )
		{
			cum += Vector3.DistanceBetween( _splinePoints[i - 1], _splinePoints[i] );
			_splineCumLen[i] = cum;
		}
		_totalSplineLen = MathF.Max( 1f, cum );
		for ( var wi = 0; wi < _waypointArcDist.Length; wi++ )
		{
			var idx = wi * Subdivs;
			if ( idx < _splineCumLen.Count )
				_waypointArcDist[wi] = _splineCumLen[idx];
		}
	}

	private void BuildSpline()
	{
		_splinePoints.Clear();
		_splineCumLen.Clear();
		var n = Waypoints.Count;
		_waypointArcDist = new float[n];
		const int Subdivs = 28;

		var cum = 0f;
		for ( var seg = 0; seg < n; seg++ )
		{
			_waypointArcDist[seg] = cum;
			var p0 = Waypoints[(seg - 1 + n) % n];
			var p1 = Waypoints[seg];
			var p2 = Waypoints[(seg + 1) % n];
			var p3 = Waypoints[(seg + 2) % n];

			for ( var s = 0; s < Subdivs; s++ )
			{
				var u = s / (float)Subdivs;
				var pt = EvalCentripetalCatmullRom( p0, p1, p2, p3, u );
				if ( _splinePoints.Count > 0 )
					cum += Vector3.DistanceBetween( _splinePoints[^1], pt );
				_splinePoints.Add( pt );
				_splineCumLen.Add( cum );
			}
		}

		// Close the loop seamlessly back to waypoint 0
		if ( _splinePoints.Count > 1 )
		{
			cum += Vector3.DistanceBetween( _splinePoints[^1], _splinePoints[0] );
			_splinePoints.Add( _splinePoints[0] );
			_splineCumLen.Add( cum );
		}
		_totalSplineLen = MathF.Max( 1f, cum );
	}

	private static Vector3 EvalCentripetalCatmullRom( Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float u )
	{
		static float KnotStep( Vector3 a, Vector3 b )
		{
			var d = Vector3.DistanceBetween( a, b );
			return MathF.Max( 1e-3f, MathF.Sqrt( d ) ); // alpha = 0.5 centripetal
		}

		var t0 = 0f;
		var t1 = t0 + KnotStep( p0, p1 );
		var t2 = t1 + KnotStep( p1, p2 );
		var t3 = t2 + KnotStep( p2, p3 );
		var t = MathX.Lerp( t1, t2, u );

		var a1 = (t1 - t) / (t1 - t0) * p0 + (t - t0) / (t1 - t0) * p1;
		var a2 = (t2 - t) / (t2 - t1) * p1 + (t - t1) / (t2 - t1) * p2;
		var a3 = (t3 - t) / (t3 - t2) * p2 + (t - t2) / (t3 - t2) * p3;

		var b1 = (t2 - t) / (t2 - t0) * a1 + (t - t0) / (t2 - t0) * a2;
		var b2 = (t3 - t) / (t3 - t1) * a2 + (t - t1) / (t3 - t1) * a3;

		return (t2 - t) / (t2 - t1) * b1 + (t - t1) / (t2 - t1) * b2;
	}

	private float WrapArc( float d )
	{
		if ( _totalSplineLen <= 0f ) return 0f;
		d %= _totalSplineLen;
		return d < 0f ? d + _totalSplineLen : d;
	}

	private float ForwardArcDistanceTo( float targetArc )
	{
		var delta = WrapArc( targetArc - _arcDist );
		return delta;
	}

	private Vector3 SampleSplinePosition( float d )
	{
		if ( _splinePoints.Count < 2 ) return Waypoints.Count > 0 ? Waypoints[0] : WorldPosition;
		d = WrapArc( d );
		var lo = 0;
		var hi = _splineCumLen.Count - 1;
		while ( lo + 1 < hi )
		{
			var mid = (lo + hi) >> 1;
			if ( _splineCumLen[mid] <= d ) lo = mid;
			else hi = mid;
		}
		var segLen = MathF.Max( 1e-4f, _splineCumLen[hi] - _splineCumLen[lo] );
		var frac = Math.Clamp( (d - _splineCumLen[lo]) / segLen, 0f, 1f );
		return Vector3.Lerp( _splinePoints[lo], _splinePoints[hi], frac );
	}

	private Vector3 SampleSplineTangent( float d )
	{
		const float Step = 65f;
		var a = SampleSplinePosition( d - Step );
		var b = SampleSplinePosition( d + Step );
		var diff = b - a;
		return diff.LengthSquared > 1e-4f ? diff.Normal : Vector3.Forward;
	}

	private static float SmootherStep( float t )
	{
		t = Math.Clamp( t, 0f, 1f );
		return t * t * t * (t * (t * 6f - 15f) + 10f);
	}

	private void EnsureAnimClips()
	{
		if ( _clipsChecked ) return;
		_skinned ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_skinned.IsValid() || _skinned.Model is null || _skinned.Model.IsError ) return;
		_clipsChecked = true;

		if ( _skinned.Model.GetData<SourceModelSequenceData[]>() is not { Length: > 0 } )
			return;

		var seqs = ModelSequences.Of( _skinned.Model );
		_fwdPoseClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "pose_strafe_forward", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_idlePoseClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "test", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "pose", StringComparison.OrdinalIgnoreCase ) )?.Name;

		if ( !string.IsNullOrEmpty( _fwdPoseClip ) || !string.IsNullOrEmpty( _idlePoseClip ) )
		{
			_animPlayer = new AnimationPlayer();
			var clips = new List<(string, bool)>();
			if ( !string.IsNullOrEmpty( _idlePoseClip ) ) clips.Add( (_idlePoseClip, true) );
			if ( !string.IsNullOrEmpty( _fwdPoseClip ) && _fwdPoseClip != _idlePoseClip ) clips.Add( (_fwdPoseClip, true) );
			_activeClip = _fwdPoseClip ?? _idlePoseClip;
			_animPlayer.Ensure( _skinned, clips, _activeClip );
		}
	}

	private bool TryGetAttachmentLocal( string attachName, out Transform localTx )
	{
		if ( _skinned.IsValid() )
		{
			if ( _skinned.Model?.Attachments.GetTransform( attachName ) is { } modelTx )
			{
				localTx = modelTx;
				return true;
			}
			if ( _skinned.GetAttachment( attachName ) is { } worldTx )
			{
				localTx = WorldTransform.ToLocal( worldTx );
				return true;
			}
		}
		localTx = global::Transform.Zero;
		return false;
	}

	private void EnsureThrusterVfx()
	{
		if ( _vfxBuilt || Application.IsDedicatedServer ) return;
		_vfxBuilt = true;
		_skinned ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();

		foreach ( var spec in EngineSpecs )
		{
			var anchor = new GameObject( GameObject, true, $"ship_thruster_{spec.Name}" );
			anchor.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			if ( TryGetAttachmentLocal( spec.Name, out var localTx ) )
			{
				anchor.LocalPosition = localTx.Position;
				anchor.LocalRotation = localTx.Rotation;
			}
			else
			{
				anchor.LocalPosition = spec.FallbackLocal;
				anchor.LocalRotation = spec.FallbackRot;
			}

			// 1. Primary 3D hover jet (hovership_afterburner_main.rmdl plasma cone + fire + glow + refraction)
			var jetGo = new GameObject( anchor, true, $"vfx_jet_{spec.Name}" );
			jetGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var jet = jetGo.AddComponent<ApexVfxPlayer>();
			jet.EffectName = "P_veh_hovertank_jet_main";
			jet.Loop = true;
			jet.Scale = 1f;

			// 2. Cruise & liftoff afterburner (shock diamonds + exhaust bloom + trail smoke)
			var abGo = new GameObject( anchor, true, $"vfx_afterburn_{spec.Name}" );
			abGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var ab = abGo.AddComponent<ApexVfxPlayer>();
			ab.EffectName = "P_veh_hovertank_afterburn";
			ab.Loop = true;
			ab.Scale = 1f;

			_engines.Add( new EngineSlot
			{
				AttachName = spec.Name,
				FallbackLocal = spec.FallbackLocal,
				FallbackRot = spec.FallbackRot,
				Anchor = anchor,
				MainJet = jet,
				Afterburner = ab,
			} );
		}

		// Dual balanced under-hull engine downwash lights (front & aft) modulated smoothly with thrust intensity
		foreach ( var xOfs in new[] { 340f, -340f } )
		{
			var lightGo = new GameObject( GameObject, true, xOfs > 0f ? "thruster_glow_front" : "thruster_glow_rear" )
			{
				LocalPosition = new Vector3( xOfs, 0f, -210f ),
			};
			lightGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var light = lightGo.AddComponent<PointLight>();
			light.LightColor = new Color( 0.28f, 0.72f, 1.0f ) * 2.8f;
			light.Radius = 950f;
			light.Shadows = false;
			_engineLights.Add( light );
		}
	}

	private void SyncEngineAnchorsAndVfx( float dt )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !_vfxBuilt ) EnsureThrusterVfx();

		var wantAfterburn = State == ShipState.Flying && CurrentSpeed > CruiseSpeed * 0.42f
			|| State == ShipState.Ascending;
		var targetThrust = State switch
		{
			ShipState.Flying => Math.Clamp( 0.55f + (CurrentSpeed / MathF.Max( 1f, ApproachSpeed )) * 0.45f, 0.45f, 1f ),
			ShipState.Ascending => 1.0f,
			ShipState.Descending => 0.48f,
			ShipState.Docked => 0.32f,
			_ => 0.5f,
		};
		_thrustIntensity = MathX.Lerp( _thrustIntensity, targetThrust, MathF.Min( 1f, dt * 3.0f ) );

		foreach ( var slot in _engines )
		{
			if ( !slot.Anchor.IsValid() ) continue;
			// Keep every engine VFX locked tightly to animated nacelle bones
			if ( _skinned.IsValid() && _skinned.GetAttachment( slot.AttachName ) is { } worldTx )
			{
				var local = WorldTransform.ToLocal( worldTx );
				slot.Anchor.LocalPosition = local.Position;
				slot.Anchor.LocalRotation = local.Rotation;
			}
			if ( slot.MainJet.IsValid() )
				slot.MainJet.SetControlPointVector( 1, new Vector3( _thrustIntensity, 0f, 0f ) );

			if ( slot.Afterburner.IsValid() )
			{
				if ( wantAfterburn != _afterburnActive )
				{
					if ( wantAfterburn && !slot.Afterburner.GameObject.Enabled )
						slot.Afterburner.GameObject.Enabled = true;
					slot.Afterburner.SetEmissionPaused( !wantAfterburn );
				}
				if ( wantAfterburn )
					slot.Afterburner.SetControlPointVector( 1, new Vector3( _thrustIntensity, 0f, 0f ) );
			}
		}
		_afterburnActive = wantAfterburn;

		var pulse = 0.92f + 0.08f * MathF.Sin( Time.Now * 9.5f );
		var lightIntensity = (1.6f + _thrustIntensity * 2.2f) * pulse;
		var lightCol = new Color( 0.28f, 0.74f, 1.0f ) * lightIntensity;
		foreach ( var light in _engineLights )
		{
			if ( light.IsValid() )
				light.LightColor = lightCol;
		}
	}

	private void DeployBoardingZiplines()
	{
		RetractBoardingZiplines();
		if ( !Scene.IsValid() ) return;

		var anchors = _nextWpIndex < WaypointZiplineAnchors.Count ? WaypointZiplineAnchors[_nextWpIndex] : null;
		var usedAnchors = new HashSet<int>();
		var lines = new List<ApexZiplineNetwork.LineData>();

		var root = new GameObject( true, $"{GameObject.Name}_boarding_ziplines" )
		{
			Parent = GameObject.Parent,
			IsStatic = false,
		};
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		// Load real Apex zipline texture if available for crisp rope shading
		Texture ziplineTex = null;
		if ( Sandbox.Mounting.Directory.Get( "r5" ) is ApexMount mount )
		{
			var mat = mount.Assets?.LoadMaterial( "cable/zipline_w_shadows_fog", "source1/r5/materials/cable/zipline_w_shadows_fog.vmat" )
				?? mount.Assets?.LoadMaterial( "cable/zipline", "source1/r5/materials/cable/zipline.vmat" );
			ziplineTex = mat?.GetTexture( "g_tColor" );
		}

		for ( var mi = 0; mi < ZiplineMounts.Length; mi++ )
		{
			var mountSpec = ZiplineMounts[mi];
			var topWorld = TryGetAttachmentLocal( mountSpec.Name, out var attLocal )
				? WorldTransform.PointToWorld( attLocal.Position )
				: WorldTransform.PointToWorld( mountSpec.FallbackLocal );

			Vector3 groundPos = default;
			var hasGround = false;

			// 1. Prefer real map-authored ground zipline info_target anchors (Kings Canyon)
			if ( anchors is { Count: > 0 } )
			{
				var bestIdx = -1;
				var bestDistSq = 3400f * 3400f;
				for ( var ai = 0; ai < anchors.Count; ai++ )
				{
					if ( usedAnchors.Contains( ai ) ) continue;
					var dsq = (anchors[ai] - topWorld).LengthSquared;
					if ( dsq < bestDistSq && anchors[ai].z < topWorld.z - 100f )
					{
						bestDistSq = dsq;
						bestIdx = ai;
					}
				}
				if ( bestIdx >= 0 )
				{
					usedAnchors.Add( bestIdx );
					groundPos = anchors[bestIdx] + Vector3.Up * 42f;
					hasGround = true;
				}
			}

			// 2. Fallback: raycast cleanly outward and downward from the ship mount onto terrain/buildings
			if ( !hasGround )
			{
				var outward = WorldTransform.NormalToWorld( mountSpec.OutwardLocal ).WithZ( 0 );
				if ( outward.LengthSquared < 0.01f ) outward = WorldRotation.Right;
				outward = outward.Normal;

				var rayStart = topWorld + outward * 80f + Vector3.Down * 40f;
				var rayDir = (outward * 0.42f + Vector3.Down * 0.91f).Normal;
				var tr = Scene.Trace.Ray( rayStart, rayStart + rayDir * 2600f )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "trigger" )
					.Run();
				if ( tr.Hit && tr.Distance >= 140f && tr.Distance <= 2500f && tr.Normal.z > 0.35f )
				{
					groundPos = tr.EndPosition + Vector3.Up * 44f;
					hasGround = true;
				}
			}

			if ( !hasGround ) continue;
			var topAttach = topWorld + Vector3.Up * 16f;
			var len = Vector3.DistanceBetween( groundPos, topAttach );
			if ( len < 140f || len > 3400f ) continue;

			// Build 6-point slightly sagging cable from ground anchor up to ship deck mount
			var pts = new Vector3[6];
			for ( var k = 0; k < 6; k++ )
			{
				var t = k / 5f;
				var sag = MathF.Sin( t * MathF.PI ) * MathF.Min( 22f, len * 0.016f );
				pts[k] = Vector3.Lerp( groundPos, topAttach, t ) + Vector3.Down * sag;
			}

			var ropeGo = new GameObject( root, true, $"ship_zipline_{mi}" );
			ropeGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var lr = ropeGo.AddComponent<LineRenderer>();
			lr.UseVectorPoints = true;
			lr.VectorPoints = [.. pts];
			lr.Face = SceneLineObject.FaceMode.Cylinder;
			lr.CylinderSegments = 8;
			lr.SplineInterpolation = 3;
			lr.Width = 0.65f;
			lr.Opaque = true;
			lr.Lighting = false;
			lr.CastShadows = false;
			lr.Color = new Color( 0.88f, 0.92f, 0.98f );
#pragma warning disable CS0618
			if ( ziplineTex.IsValid() )
			{
				lr.Texturing = lr.Texturing with
				{
					Texture = ziplineTex,
					WorldSpace = true,
					UnitsPerTexture = 9f,
				};
			}
#pragma warning restore CS0618

			lines.Add( new ApexZiplineNetwork.LineData
			{
				Points = pts,
				IsZiprail = false,
				IsVertical = false,
				SpeedScale = 1.0f,
				AutoDetachDistance = 84f,
				MountReverseDistance = 140f,
				Width = 2.5f,
				RopeRenderer = lr,
			} );
		}

		if ( lines.Count > 0 )
		{
			var net = root.AddComponent<ApexZiplineNetwork>();
			net.Lines = lines;
			_boardingZiplinesRoot = root;
		}
		else
		{
			root.Destroy();
		}
	}

	private void RetractBoardingZiplines()
	{
		if ( _boardingZiplinesRoot.IsValid() )
		{
			_boardingZiplinesRoot.Destroy();
			_boardingZiplinesRoot = null;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Waypoints is null || Waypoints.Count < 2 || _totalSplineLen <= 1f ) return;
		var dt = MathF.Min( Time.Delta, 0.05f );
		if ( dt <= 0f ) return;

		_prevPos = WorldPosition;
		_prevRot = WorldRotation;

		var hasLanding = _nextWpIndex < LandingHeights.Count && float.IsFinite( LandingHeights[_nextWpIndex] );
		var targetArc = _waypointArcDist[_nextWpIndex];
		var distToWp = ForwardArcDistanceTo( targetArc );

		// Subtle continuous dreadnought hover suspension heave & micro-swell
		var hoverHeave = MathF.Sin( Time.Now * 0.85f ) * 4.5f + MathF.Sin( Time.Now * 1.65f ) * 1.5f;
		var hoverSwellRoll = MathF.Sin( Time.Now * 0.62f ) * 0.45f;
		var hoverSwellPitch = MathF.Cos( Time.Now * 0.74f ) * 0.35f;

		switch ( State )
		{
			case ShipState.Flying:
			{
				// Choose smooth target speed: brisk approach over long open legs, gentle cruise near POIs,
				// and exact kinematic deceleration v = sqrt(2 * a * d) into docking pads!
				var desiredSpeed = distToWp > 3400f ? ApproachSpeed : CruiseSpeed;
				if ( hasLanding )
				{
					var brakeDist = (desiredSpeed * desiredSpeed) / (2f * FlightDecel) + 180f;
					if ( distToWp < brakeDist )
					{
						var brakeVel = MathF.Sqrt( MathF.Max( 0f, 2f * FlightDecel * MathF.Max( 0f, distToWp - 8f ) ) );
						desiredSpeed = MathF.Min( desiredSpeed, MathF.Max( 24f, brakeVel ) );
					}
				}

				var speedDelta = desiredSpeed - CurrentSpeed;
				var maxChange = (speedDelta >= 0f ? FlightAccel : FlightDecel) * dt;
				CurrentSpeed += Math.Clamp( speedDelta, -maxChange, maxChange );

				var stepDist = CurrentSpeed * dt;
				if ( hasLanding && distToWp <= MathF.Max( 22f, stepDist * 1.15f ) )
				{
					// Arrive cleanly over the landing pad without position snap!
					_arcDist = targetArc;
					var overPad = SampleSplinePosition( _arcDist );
					_dockXY = overPad.WithZ( 0 );
					_cruiseZ = overPad.z;
					_dockBaseZ = LandingHeights[_nextWpIndex];
					_vertStartZ = WorldPosition.z;
					_vertTargetZ = _dockBaseZ;
					_vertDuration = Math.Clamp( MathF.Abs( _vertTargetZ - _vertStartZ ) / MathF.Max( 60f, VerticalSpeed ), 5.5f, 14f );
					_vertElapsed = 0f;
					CurrentSpeed = 0f;
					State = ShipState.Descending;
					WorldPosition = new Vector3( _dockXY.x, _dockXY.y, _vertStartZ );
				}
				else
				{
					if ( !hasLanding && distToWp <= MathF.Max( 45f, stepDist * 1.25f ) )
						_nextWpIndex = (_nextWpIndex + 1) % Waypoints.Count;

					_arcDist = WrapArc( _arcDist + stepDist );
					var splinePos = SampleSplinePosition( _arcDist );
					var tangent = SampleSplineTangent( _arcDist );
					WorldPosition = splinePos + Vector3.Up * (hoverHeave * 0.45f);

					// Smoothly track spline heading, blending seamlessly into landing pad heading on final approach
					var horizTan = tangent.WithZ( 0 );
					var desiredYaw = horizTan.LengthSquared > 1e-4f
						? MathF.Atan2( horizTan.y, horizTan.x ) * (180f / MathF.PI)
						: _currentYaw;

					if ( hasLanding && distToWp < 950f && _nextWpIndex < WaypointYaws.Count && float.IsFinite( WaypointYaws[_nextWpIndex] ) )
					{
						var alignT = SmootherStep( 1f - distToWp / 950f );
						var padYawDelta = Angles.NormalizeAngle( WaypointYaws[_nextWpIndex] - desiredYaw );
						desiredYaw = Angles.NormalizeAngle( desiredYaw + padYawDelta * alignT );
					}

					var yawErr = Angles.NormalizeAngle( desiredYaw - _currentYaw );
					var targetYawVel = Math.Clamp( yawErr * 1.45f, -24f, 24f );
					_yawVelocity = MathX.Lerp( _yawVelocity, targetYawVel, MathF.Min( 1f, dt * 2.8f ) );
					_currentYaw = Angles.NormalizeAngle( _currentYaw + _yawVelocity * dt );

					// Graceful banking roll proportional to turn rate + subtle hard-turn audio cue
					var speedFactor = Math.Clamp( CurrentSpeed / MathF.Max( 1f, CruiseSpeed ), 0.15f, 1.15f );
					var desiredRoll = Math.Clamp( -_yawVelocity * 0.46f * speedFactor, -MaxBankDegrees, MaxBankDegrees ) + hoverSwellRoll;
					_currentRoll = MathX.Lerp( _currentRoll, desiredRoll, MathF.Min( 1f, dt * 2.4f ) );

					if ( MathF.Abs( _yawVelocity ) > 14f && CurrentSpeed > 240f && _sinceHardTurnSound > 12f )
					{
						_sinceHardTurnSound = 0f;
						ApexMilesPlayer.PlayAt( "HoverTank_Mvmt_HardTurn", WorldPosition, 0.72f );
					}

					// Natural flight pitch: climb/descent slope + gentle nose-down under acceleration / nose-up flare under braking
					var accelPitch = Math.Clamp( -speedDelta * 0.018f, -2.2f, 3.0f );
					var slopePitch = Math.Clamp( -tangent.z * 9f, -4.5f, 4.5f );
					var desiredPitch = Math.Clamp( slopePitch + accelPitch, -MaxPitchDegrees, MaxPitchDegrees ) + hoverSwellPitch;
					_currentPitch = MathX.Lerp( _currentPitch, desiredPitch, MathF.Min( 1f, dt * 2.2f ) );
				}
				break;
			}

			case ShipState.Descending:
			{
				_vertElapsed += dt;
				var t = Math.Clamp( _vertElapsed / _vertDuration, 0f, 1f );
				var s = SmootherStep( t );
				var z = MathX.Lerp( _vertStartZ, _vertTargetZ, s );
				WorldPosition = new Vector3( _dockXY.x, _dockXY.y, z );

				// Smoothly level out and lock to the landing pad's authored heading
				_yawVelocity = MathX.Lerp( _yawVelocity, 0f, MathF.Min( 1f, dt * 3f ) );
				if ( _nextWpIndex < WaypointYaws.Count && float.IsFinite( WaypointYaws[_nextWpIndex] ) )
				{
					var yawErr = Angles.NormalizeAngle( WaypointYaws[_nextWpIndex] - _currentYaw );
					_currentYaw = Angles.NormalizeAngle( _currentYaw + Math.Clamp( yawErr * 1.4f, -18f, 18f ) * dt );
				}
				_currentRoll = MathX.Lerp( _currentRoll, hoverSwellRoll * 0.6f, MathF.Min( 1f, dt * 2.5f ) );
				_currentPitch = MathX.Lerp( _currentPitch, hoverSwellPitch * 0.6f, MathF.Min( 1f, dt * 2.5f ) );

				if ( t >= 1f )
				{
					State = ShipState.Docked;
					_stateTimer = DockDuration;
					ApexMilesPlayer.PlayAt( "HoverTank_Mvmt_ThrusterStop", WorldPosition, 0.85f );
					DeployBoardingZiplines();
				}
				break;
			}

			case ShipState.Docked:
			{
				_stateTimer -= dt;
				WorldPosition = new Vector3( _dockXY.x, _dockXY.y, _dockBaseZ + hoverHeave );
				_currentRoll = MathX.Lerp( _currentRoll, hoverSwellRoll, MathF.Min( 1f, dt * 2.2f ) );
				_currentPitch = MathX.Lerp( _currentPitch, hoverSwellPitch, MathF.Min( 1f, dt * 2.2f ) );

				if ( _stateTimer <= 0f )
				{
					RetractBoardingZiplines();
					_vertStartZ = WorldPosition.z;
					_vertTargetZ = _cruiseZ;
					_vertDuration = Math.Clamp( MathF.Abs( _vertTargetZ - _vertStartZ ) / MathF.Max( 60f, VerticalSpeed ), 5.5f, 14f );
					_vertElapsed = 0f;
					State = ShipState.Ascending;
					ApexMilesPlayer.PlayAt( "HoverTank_Mvmt_ThrusterStart_Survival", WorldPosition, 0.85f );
				}
				break;
			}

			case ShipState.Ascending:
			{
				_vertElapsed += dt;
				var t = Math.Clamp( _vertElapsed / _vertDuration, 0f, 1f );
				var s = SmootherStep( t );
				var z = MathX.Lerp( _vertStartZ, _vertTargetZ, s );
				WorldPosition = new Vector3( _dockXY.x, _dockXY.y, z );

				// Gently yaw toward the outgoing spline tangent during the upper half of liftoff
				if ( t > 0.35f )
				{
					var outTan = SampleSplineTangent( _arcDist + 120f ).WithZ( 0 );
					if ( outTan.LengthSquared > 1e-4f )
					{
						var targetYaw = MathF.Atan2( outTan.y, outTan.x ) * (180f / MathF.PI);
						var yawErr = Angles.NormalizeAngle( targetYaw - _currentYaw );
						_currentYaw = Angles.NormalizeAngle( _currentYaw + Math.Clamp( yawErr * 1.1f, -15f, 15f ) * dt );
					}
				}
				_currentRoll = MathX.Lerp( _currentRoll, hoverSwellRoll * 0.7f, MathF.Min( 1f, dt * 2.5f ) );
				_currentPitch = MathX.Lerp( _currentPitch, -1.8f * MathF.Sin( t * MathF.PI ) + hoverSwellPitch, MathF.Min( 1f, dt * 2.5f ) );

				if ( t >= 1f )
				{
					_nextWpIndex = (_nextWpIndex + 1) % Waypoints.Count;
					State = ShipState.Flying;
				}
				break;
			}
		}

		WorldRotation = Rotation.From( new Angles( _currentPitch, _currentYaw, _currentRoll ) );
		UpdateAnimation();
		SyncEngineAnchorsAndVfx( dt );
		CarryLooseProps();
		UpdateAudio();
	}

	private void UpdateAnimation()
	{
		if ( _animPlayer is null || !_skinned.IsValid() ) return;
		var wantClip = (State == ShipState.Flying && CurrentSpeed > 120f && !string.IsNullOrEmpty( _fwdPoseClip ))
			? _fwdPoseClip
			: (_idlePoseClip ?? _fwdPoseClip);
		if ( !string.IsNullOrEmpty( wantClip ) && wantClip != _activeClip )
		{
			_activeClip = wantClip;
			_animPlayer.Play( wantClip, 0.35f );
		}
	}

	private void CarryLooseProps()
	{
		// Sandbox.PlayerController natively tracks moving non-static GroundObjects without double-carry.
		// Only carry loose dynamic Rigidbody props/items resting on the ship's decks.
		var moveDelta = WorldPosition - _prevPos;
		var deltaRot = WorldRotation * _prevRot.Inverse;
		if ( moveDelta.LengthSquared < 1e-6f && MathF.Abs( deltaRot.Angles().yaw ) < 1e-4f )
			return;

		var invPrev = new Transform( _prevPos, _prevRot );
		var nextTx = new Transform( WorldPosition, WorldRotation );
		foreach ( var rb in Scene.GetAllComponents<Rigidbody>() )
		{
			if ( !rb.IsValid() || !rb.MotionEnabled ) continue;
			var go = rb.GameObject;
			if ( go == GameObject || go.IsDescendant( GameObject ) ) continue;
			if ( go.Components.GetInAncestorsOrSelf<PlayerController>() is not null ) continue;

			var local = invPrev.PointToLocal( go.WorldPosition );
			if ( MathF.Abs( local.x ) > 1100f || MathF.Abs( local.y ) > 620f || local.z < -260f || local.z > 420f )
				continue;

			go.WorldPosition = nextTx.PointToWorld( local );
			go.WorldRotation = deltaRot * go.WorldRotation;
		}
	}

	private void UpdateAudio()
	{
		if ( Application.IsDedicatedServer ) return;

		if ( _engineSounds.Count == 0 )
		{
			var h = ApexMilesPlayer.Play( "HoverTank_Mvmt_Engine_Survival", GameObject, world: true, volume: 0.65f, loop: true, stillActive: () => this.IsValid() );
			_engineSounds.AddRange( h );
		}
		else
		{
			for ( var i = _engineSounds.Count - 1; i >= 0; i-- )
			{
				if ( _engineSounds[i] is null || !_engineSounds[i].IsPlaying )
					_engineSounds.RemoveAt( i );
				else
					_engineSounds[i].Position = WorldPosition;
			}
		}

		// Secondary thruster roar loop active during cruise flight & ascent
		var wantThrusterRoar = State is ShipState.Flying or ShipState.Ascending;
		if ( wantThrusterRoar && _thrusterSounds.Count == 0 )
		{
			var h = ApexMilesPlayer.Play( "HoverTank_Mvmt_Thrusters_Survival", GameObject, world: true, volume: 0.55f, loop: true, stillActive: () => this.IsValid() && State is ShipState.Flying or ShipState.Ascending );
			_thrusterSounds.AddRange( h );
		}
		else if ( !wantThrusterRoar && _thrusterSounds.Count > 0 )
		{
			foreach ( var h in _thrusterSounds )
				if ( h.IsValid() ) h.Stop( 0.6f );
			_thrusterSounds.Clear();
		}
		else
		{
			for ( var i = _thrusterSounds.Count - 1; i >= 0; i-- )
			{
				if ( _thrusterSounds[i] is null || !_thrusterSounds[i].IsPlaying )
					_thrusterSounds.RemoveAt( i );
				else
					_thrusterSounds[i].Position = WorldPosition;
			}
		}
	}

	protected override void OnDestroy()
	{
		RetractBoardingZiplines();
		foreach ( var h in _engineSounds )
			if ( h.IsValid() ) h.Stop( 0.2f );
		_engineSounds.Clear();
		foreach ( var h in _thrusterSounds )
			if ( h.IsValid() ) h.Stop( 0.2f );
		_thrusterSounds.Clear();
	}
}

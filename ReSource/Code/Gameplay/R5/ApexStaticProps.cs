using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace Respawn.R5;

internal readonly record struct ApexStaticPropEntry(
	Model Model,
	Transform Transform,
	int Skin,
	bool CastShadows,
	bool TwoSidedShadows,
	bool RenderVisual,
	bool HasCollision,
	float BoundDiag = 256f,
	bool IsGrassScatter = false,
	ApexModelBuilder.HlodSource HlodSource = null,
	bool AlwaysVisible = false );

/// <summary>
/// Holds decoded static prop placement lists per Apex Legends map so <see cref="ApexStaticPropLoader"/>
/// can spawn GPU-batched <see cref="SceneModel"/>s and spatially streamed Rubikon <see cref="PhysicsBody"/> collision
/// directly into the live scene without s&amp;box's 250k-GameObject <c>SceneFile</c> JSON overhead or Vulkan
/// <c>Pass constant region is full</c> overflow.
/// </summary>
internal static class ApexStaticPropRegistry
{
	private static readonly ConcurrentDictionary<string, List<ApexStaticPropEntry>> _maps = new( StringComparer.OrdinalIgnoreCase );

	public static void Set( string mapName, List<ApexStaticPropEntry> entries )
	{
		if ( string.IsNullOrEmpty( mapName ) )
			return;
		foreach ( var key in _maps.Keys )
		{
			if ( !string.Equals( key, mapName, StringComparison.OrdinalIgnoreCase ) )
				_maps.TryRemove( key, out _ );
		}
		_maps[mapName] = entries;
	}

	public static void ClearAll() => _maps.Clear();

	public static bool TryGet( string mapName, out List<ApexStaticPropEntry> entries )
	{
		if ( !string.IsNullOrEmpty( mapName ) && _maps.TryGetValue( mapName, out entries ) )
			return true;
		entries = null;
		return false;
	}
}

/// <summary>
/// Lightweight <see cref="Collider"/> owner attached to the world object so every chunked static-prop
/// <see cref="PhysicsShape"/> reports a valid <c>GameObject</c>, <c>Collider</c>, <c>Surface</c>, and <c>solid</c> tag
/// to <see cref="PlayerController"/>, traces, footsteps, and weapon impacts.
/// </summary>
[Hide]
public sealed class ApexStaticPropCollider : Collider
{
	protected override IEnumerable<PhysicsShape> CreatePhysicsShapes( PhysicsBody targetBody, Transform local ) => [];
}

/// <summary>
/// Zero-hitch background-planned, true circular per-prop pooled streamer for Apex Legends maps:
/// - Small/medium maps (&lt;= 28k props): spawns 100% of visuals, grass &amp; collision immediately.
/// - Giant BR maps (World's Edge, Kings Canyon, Broken Moon, Olympus, E-District, Storm Point):
///   - Tier 0 (Landmarks &amp; Architecture, diag &gt;= 360u): ALWAYS rendered &amp; solid map-wide (zero skyline pop-in!).
///   - Tier 1 (Medium props, 110u..360u): per-prop circular radius ~14,500u * <see cref="StreamRadiusScale"/>.
///   - Tier 2 (Small props/detail, &lt; 110u): per-prop circular radius ~7,500u * <see cref="StreamRadiusScale"/>.
///   - Tier 3 (Grass, flowers, clovers &amp; foliage): per-prop circular radius ~5,200u * <see cref="StreamRadiusScale"/>.
///   - Streamed PhysicsBodies: circular radius ~7,000u * <see cref="StreamRadiusScale"/> (inner 2,400u always prioritized!).
/// Eliminates square chunk popping by testing every individual prop's Euclidean distance on a background worker thread
/// (<c>GameTask.RunInThreadAsync</c>) and pooling/reusing <see cref="SceneModel"/>s via
/// <c>RenderingEnabled</c> + <c>Transform</c> swaps under a strict &lt;= 1.0 ms/frame wall-clock budget.
/// </summary>
[Title( "Apex Static Prop Loader" ), Category( "Respawn" )]
public sealed class ApexStaticPropLoader : Component
{
	private enum VisTier : byte { Medium = 0, Near = 1, Grass = 2 }

	private readonly record struct PropMeta( float X, float Y, VisTier Tier );

	[ConVar( "apex_stream_radius", Help = "Multiplier for Apex Legends BR map circular prop/grass streaming radius (0.5 - 10.0, default 2.0 = 300m)." )]
	public static float StreamRadiusScale { get; set; } = 2.0f;

	public const float MinRadiusScale = 0.5f;
	public const float MaxRadiusScale = 10.0f;
	public const float UnitsPerMeter = 39.37f;

	public static float EffectiveRadiusScale => Math.Clamp( StreamRadiusScale, MinRadiusScale, MaxRadiusScale );

	// Base circular radii at 1x (multiplied by EffectiveRadiusScale; default 2x = 300m medium / 135m small / 95m grass; slider up to 10x = 1500m!)
	public const float BaseMediumLoadRadius = 5905.5f;   // 150m at 1x, 300m at 2x (default), 1500m at 10x
	public const float BaseMediumUnloadRadius = 7086.6f; // 180m at 1x
	public const float BaseNearLoadRadius = 2657.5f;     // 67.5m at 1x, 135m at 2x
	public const float BaseNearUnloadRadius = 3445.0f;   // 87.5m at 1x
	public const float BaseGrassLoadRadius = 1870.0f;    // 47.5m at 1x, 95m at 2x
	public const float BaseGrassUnloadRadius = 2460.0f;  // 62.5m at 1x
	public const float BasePhysicsLoadRadius = 4200f;
	public const float BasePhysicsUnloadRadius = 5400f;
	private const float ImmediatePhysicsRadius = 2400f;

	public static int RadiusMetersAtScale( float scale ) =>
		(int)MathF.Round( BaseMediumLoadRadius * Math.Clamp( scale, MinRadiusScale, MaxRadiusScale ) / UnitsPerMeter );

	public static float ScaleFromMeters( float meters ) =>
		Math.Clamp( (meters * UnitsPerMeter) / BaseMediumLoadRadius, MinRadiusScale, MaxRadiusScale );

	private const float BucketSize = 1024f;
	private const float HlodCellSize = 4096f;
	private const float MegaLandmarkMinDiag = 3000f;
	private const float LandmarkMinDiag = 420f;
	private const float HlodMinDiag = 240f;
	private const float MediumMinDiag = 110f;
	private const float BaseHlodLoadRadius = 5200f;
	private const float BaseHlodUnloadRadius = 6400f;
	private const float BaseHlodFarCullRadius = 85000f;
	private const float BaseHlodFarShowRadius = 78000f;
	private const int StreamThresholdProps = 28000;
	private const int MaxAlwaysShapesPerBody = 128;
	private const int MaxStreamShapesPerBody = 20;
	private const int MaxPooledSceneModels = 12000;
	private const int MaxHlodMeshVerts = 64000;

	// Strict main-thread wall-clock budgets for buttery-smooth frame pacing
	private const double DespawnBudgetMs = 0.25;
	private const double TotalVisBudgetMs = 0.72;
	private const double TotalFrameBudgetMs = 0.98;
	private const double HlodWarmupUploadBudgetMs = 3.5;
	private const double HlodSteadyUploadBudgetMs = 1.0;
	private const int MaxVisSpawnsPerFrame = 220;
	private const int MaxVisDespawnsPerFrame = 260;
	private const int MaxPhysShapesPerFrame = 4;
	private const int MaxPhysBodyDespawnsPerFrame = 1;

	private enum HlodCellState : byte
	{
		HlodOnly = 0,
		TransitionToDetail = 1,
		DetailOnly = 2,
		TransitionToHlod = 3,
	}

	private sealed class HlodCell
	{
		public (int Cx, int Cy, int Cz) Key;
		public Vector3 Center;
		public int[] PropIndices;
		public Model HlodModel;
		public SceneModel HlodScene;
		public bool HlodVisible;
		public HlodCellState State;
		public int SpawnCursor;
		public int DespawnCursor;
		public int TriangleCount;
	}

	private sealed class BakedHlodSubmesh
	{
		public Material Material;
		public ApexModelBuilder.RigidVertex[] Vertices;
		public int[] Indices;
		public BBox Bounds;
	}

	private sealed class BakedHlodCell
	{
		public HlodCell Cell;
		public Vector3 Origin;
		public List<BakedHlodSubmesh> Submeshes;
		public int TriangleCount;
	}

	private sealed class StreamingPlan
	{
		public int[] SpawnVis;
		public int[] DespawnVis;
		public List<(int Cx, int Cy)> SpawnPhys;
		public List<(int Cx, int Cy)> DespawnPhys;
	}

	private sealed class IncrementalPhysSpawn
	{
		public (int Cx, int Cy) Cell;
		public int[] Indices;
		public int NextIndex;
		public List<PhysicsBody> Bodies;
		public PhysicsBody CurBody;
		public int CurShapes;
	}

	[Property] public string MapName { get; set; }

	public int TotalEntryCount { get; private set; }
	public int ActiveSceneModelCount => _alwaysVisuals.Count + _activeVis.Count + _activeHlodDetailVis.Count + _activeHlodSceneCount;
	public int AlwaysVisualCount => _alwaysVisuals.Count;
	public int PooledSceneModelCount => _pooledCount;
	public int ActivePhysicsBodyCount => _alwaysBodies.Count + _streamedBodyCount;
	public int HlodCellCount => _hlodCells?.Count ?? 0;
	public int ActiveHlodCellCount => _activeHlodSceneCount;
	public int HlodUploadedCount => _hlodUploadedCount;
	public int HlodTotalTriangles => _hlodTotalTriangles;
	public int HlodCoveredPropCount => _hlodCoveredProps;
	public bool IsHlodBuildComplete => _hlodCells is null || _hlodUploadedCount >= _hlodCells.Count;
	public bool IsStreamingActive => _useStreaming;

	private bool _spawned;
	private bool _useStreaming;
	private bool _createVisuals;
	private bool _createPhysics;
	private Surface _defaultSurface;
	private ApexStaticPropCollider _propCollider;

	private List<ApexStaticPropEntry> _entries;
	private PropMeta[] _meta;
	private readonly List<SceneModel> _alwaysVisuals = [];
	private readonly List<PhysicsBody> _alwaysBodies = [];

	// Immutable 1024u spatial acceleration buckets (used ONLY on background thread to find candidate props inside circle!)
	private Dictionary<(int Cx, int Cy), int[]> _visBuckets;
	private Dictionary<(int Cx, int Cy), int[]> _physBuckets;
	private HashSet<(int Cx, int Cy)> _physKeySet;

	// Live per-prop active visuals + (Model, Skin) SceneModel reuse pool (main thread only)
	private readonly Dictionary<int, SceneModel> _activeVis = [];
	private readonly Dictionary<(Model Model, int Skin), Stack<SceneModel>> _pool = [];
	private int _pooledCount;

	// Per-cell HLOD system (4096u macro cells; background-baked coarsest LOD + atomic swap with detailed props)
	private List<HlodCell> _hlodCells;
	private readonly Dictionary<int, SceneModel> _activeHlodDetailVis = [];
	private readonly ConcurrentQueue<BakedHlodCell> _readyHlodBakes = new();
	private int _activeHlodSceneCount;
	private int _hlodUploadedCount;
	private int _hlodTotalTriangles;
	private int _hlodCoveredProps;
	private Stopwatch _hlodTimer;
	private bool _hlodDoneLogged;

	// Live streamed physics bodies per 1024u bucket
	private readonly Dictionary<(int Cx, int Cy), List<PhysicsBody>> _activePhys = [];
	private int _streamedBodyCount;

	// Incremental per-item work lists & cursors (main thread only — zero chunk bursts!)
	private int[] _pendingVisSpawns = [];
	private int _visSpawnCursor;
	private int[] _pendingVisDespawns = [];
	private int _visDespawnCursor;
	private readonly Queue<(int Cx, int Cy)> _pendingPhysCells = new();
	private readonly HashSet<(int Cx, int Cy)> _pendingPhysSet = [];
	private readonly Queue<PhysicsBody> _pendingPhysDespawns = new();
	private IncrementalPhysSpawn _activePhysSpawn;

	// Background worker synchronization (SB500-safe: volatile + Interlocked + GameTask.RunInThreadAsync)
	private int _planInFlight;
	private volatile int _planGeneration;
	private volatile StreamingPlan _readyPlan;
	private bool[] _workerActiveScratch;

	private Vector3 _lastPlanPos = new( float.NaN );
	private Vector3 _lastCamPos = new( float.NaN );
	private Vector3 _smoothedCamVel;
	private float _lastRadiusScale = -1f;

	protected override void OnStart() => SpawnAll();
	protected override void OnDisabled() => ClearSpawned();
	protected override void OnDestroy() => ClearSpawned();

	private static (int Cx, int Cy) BucketOf( Vector3 pos ) =>
		((int)MathF.Floor( pos.x / BucketSize ), (int)MathF.Floor( pos.y / BucketSize ));

	private static (int Cx, int Cy, int Cz) HlodCellOf( Vector3 pos ) =>
		((int)MathF.Floor( pos.x / HlodCellSize ), (int)MathF.Floor( pos.y / HlodCellSize ), (int)MathF.Floor( pos.z / HlodCellSize ));

	private void SetHlodVisible( HlodCell cell, bool visible )
	{
		if ( cell.HlodScene is not { } sm || !sm.IsValid() )
		{
			cell.HlodVisible = false;
			return;
		}
		if ( cell.HlodVisible == visible )
			return;
		sm.RenderingEnabled = visible;
		cell.HlodVisible = visible;
		_activeHlodSceneCount += visible ? 1 : -1;
	}

	private static void ConfigureShape( PhysicsShape shape, Surface surface, Collider collider )
	{
		if ( shape is null ) return;
		shape.Surface = surface;
		shape.Collider = collider;
		shape.Tags.Add( "solid" );
		shape.Tags.Add( "world" );
	}

	private SceneModel AcquireSceneModel( in ApexStaticPropEntry entry, bool renderingEnabled = true )
	{
		var key = (entry.Model, entry.Skin);
		if ( _pool.TryGetValue( key, out var stack ) )
		{
			while ( stack.Count > 0 )
			{
				var reused = stack.Pop();
				_pooledCount--;
				if ( reused.IsValid() )
				{
					reused.Transform = entry.Transform;
					reused.Flags.CastShadows = entry.CastShadows;
					reused.Flags.CastShadowsTwoSided = entry.TwoSidedShadows;
					reused.RenderingEnabled = renderingEnabled;
					return reused;
				}
			}
		}

		var sm = new SceneModel( Scene.SceneWorld, entry.Model, entry.Transform );
		sm.Batchable = true;
		sm.UseAnimGraph = false;
		sm.Flags.IsStatic = true;
		sm.Flags.NeedsLightProbe = true;
		sm.Flags.NeedsEnvironmentMap = true;
		sm.Flags.CastShadows = entry.CastShadows;
		sm.Flags.CastShadowsTwoSided = entry.TwoSidedShadows;
		sm.RenderingEnabled = renderingEnabled;
		if ( entry.Skin > 0 )
			sm.SetMaterialGroup( $"Skin {entry.Skin}" );
		return sm;
	}

	private void ReleaseSceneModel( in ApexStaticPropEntry entry, SceneModel sm )
	{
		if ( !sm.IsValid() ) return;
		if ( _pooledCount < MaxPooledSceneModels )
		{
			sm.RenderingEnabled = false;
			var key = (entry.Model, entry.Skin);
			if ( !_pool.TryGetValue( key, out var stack ) )
				_pool[key] = stack = new Stack<SceneModel>( 8 );
			stack.Push( sm );
			_pooledCount++;
		}
		else
		{
			sm.Delete();
		}
	}

	private int AddPropShapesToBody( PhysicsBody body, in ApexStaticPropEntry entry )
	{
		var phys = entry.Model.Physics;
		if ( phys is not { Parts.Count: > 0 } )
			return 0;

		var addedShapes = 0;
		foreach ( var part in phys.Parts )
		{
			if ( part.Meshes is not null )
			{
				foreach ( var mesh in part.Meshes )
				{
					ConfigureShape( body.AddShape( mesh, entry.Transform, convertToHull: false, rebuildMass: false ), _defaultSurface, _propCollider );
					addedShapes++;
				}
			}
			if ( part.Hulls is not null )
			{
				foreach ( var hull in part.Hulls )
				{
					ConfigureShape( body.AddShape( hull, entry.Transform, rebuildMass: false ), _defaultSurface, _propCollider );
					addedShapes++;
				}
			}
			if ( part.Spheres is not null )
			{
				foreach ( var sph in part.Spheres )
				{
					var c = entry.Transform.PointToWorld( sph.Sphere.Center );
					var r = sph.Sphere.Radius * MathF.Max( entry.Transform.Scale.x, MathF.Max( entry.Transform.Scale.y, entry.Transform.Scale.z ) );
					ConfigureShape( body.AddSphereShape( c, r, rebuildMass: false ), _defaultSurface, _propCollider );
					addedShapes++;
				}
			}
			if ( part.Capsules is not null )
			{
				foreach ( var cap in part.Capsules )
				{
					var c0 = entry.Transform.PointToWorld( cap.Capsule.CenterA );
					var c1 = entry.Transform.PointToWorld( cap.Capsule.CenterB );
					var r = cap.Capsule.Radius * MathF.Max( entry.Transform.Scale.x, MathF.Max( entry.Transform.Scale.y, entry.Transform.Scale.z ) );
					ConfigureShape( body.AddCapsuleShape( c0, c1, r, rebuildMass: false ), _defaultSurface, _propCollider );
					addedShapes++;
				}
			}
		}
		return addedShapes;
	}

	private PhysicsBody CreateStaticBody() => new( Scene.PhysicsWorld )
	{
		BodyType = PhysicsBodyType.Static,
		Transform = global::Transform.Zero,
		GameObject = GameObject,
		Component = _propCollider,
		Surface = _defaultSurface,
	};

	private void SpawnAll()
	{
		if ( _spawned || Scene is null || string.IsNullOrEmpty( MapName ) )
			return;
		_spawned = true;

		if ( !ApexStaticPropRegistry.TryGet( MapName, out var entries ) || entries is null || entries.Count == 0 )
			return;

		_entries = entries;
		TotalEntryCount = entries.Count;

		var sw = Stopwatch.StartNew();
		_createVisuals = !Application.IsDedicatedServer && Scene.SceneWorld is not null;
		_createPhysics = Scene.PhysicsWorld is not null;
		_defaultSurface = _createPhysics ? (Surface.FindByName( "default" ) ?? Surface.FindByName( "concrete" )) : null;
		if ( _createPhysics )
		{
			_propCollider = GameObject.GetOrAddComponent<ApexStaticPropCollider>();
			_propCollider.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
			_propCollider.Static = true;
			_propCollider.Surface = _defaultSurface;
			if ( !GameObject.Tags.Has( "world" ) )
				GameObject.Tags.Add( "world" );
		}

		_useStreaming = entries.Count > StreamThresholdProps;
		var alwaysChunkBodies = _createPhysics ? new Dictionary<(int Cx, int Cy), (PhysicsBody Body, int Shapes)>() : null;
		var tempVisBuckets = _useStreaming ? new Dictionary<(int Cx, int Cy), List<int>>() : null;
		var tempPhysBuckets = _useStreaming ? new Dictionary<(int Cx, int Cy), List<int>>() : null;
		var tempHlodCells = (_useStreaming && _createVisuals) ? new Dictionary<(int Cx, int Cy, int Cz), List<int>>() : null;
		if ( _useStreaming )
		{
			_meta = new PropMeta[entries.Count];
			_workerActiveScratch = new bool[entries.Count];
		}

		var alwaysColCount = 0;
		var grassTotal = 0;
		_hlodCoveredProps = 0;

		for ( var i = 0; i < entries.Count; i++ )
		{
			var entry = entries[i];
			var model = entry.Model;
			if ( model is null || !model.IsValid || model.IsError )
				continue;

			var bucket = BucketOf( entry.Transform.Position );
			var isPhysLandmark = !_useStreaming || entry.AlwaysVisible || (!entry.IsGrassScatter && entry.BoundDiag >= LandmarkMinDiag);

			if ( _createVisuals && entry.RenderVisual )
			{
				if ( !_useStreaming )
				{
					_alwaysVisuals.Add( AcquireSceneModel( entry ) );
				}
				else if ( entry.AlwaysVisible || (!entry.IsGrassScatter && (entry.BoundDiag >= MegaLandmarkMinDiag || (entry.BoundDiag >= LandmarkMinDiag && entry.HlodSource is null))) )
				{
					// True giant skyline mega-landmarks (>= 3000u), train tracks, and non-HLOD skyline landmarks stay always-on map-wide!
					_alwaysVisuals.Add( AcquireSceneModel( entry ) );
				}
				else if ( !entry.IsGrassScatter && entry.BoundDiag >= HlodMinDiag && entry.HlodSource is not null )
				{
					// HLOD-managed buildings, walls, rocks, trees & medium structures (130u..2400u):
					// rendered as 1 merged HLOD SceneModel per 4096u cell when far, atomically swapped to full-LOD when near!
					var hc = HlodCellOf( entry.Transform.Position );
					if ( !tempHlodCells.TryGetValue( hc, out var hList ) )
						tempHlodCells[hc] = hList = [];
					hList.Add( i );
					_hlodCoveredProps++;
				}
				else
				{
					var tier = entry.IsGrassScatter
						? VisTier.Grass
						: (entry.BoundDiag >= MediumMinDiag ? VisTier.Medium : VisTier.Near);
					if ( tier == VisTier.Grass ) grassTotal++;
					_meta[i] = new PropMeta( entry.Transform.Position.x, entry.Transform.Position.y, tier );
					if ( !tempVisBuckets.TryGetValue( bucket, out var list ) )
						tempVisBuckets[bucket] = list = [];
					list.Add( i );
				}
			}

			if ( _createPhysics && entry.HasCollision && model.Physics is { Parts.Count: > 0 } )
			{
				if ( isPhysLandmark )
				{
					var physCell = ((int)MathF.Floor( entry.Transform.Position.x / 2048f ), (int)MathF.Floor( entry.Transform.Position.y / 2048f ));
					if ( !alwaysChunkBodies.TryGetValue( physCell, out var slot ) || slot.Shapes >= MaxAlwaysShapesPerBody )
					{
						var body = CreateStaticBody();
						slot = (body, 0);
						_alwaysBodies.Add( body );
					}
					var added = AddPropShapesToBody( slot.Body, entry );
					if ( added > 0 )
					{
						alwaysChunkBodies[physCell] = (slot.Body, slot.Shapes + added);
						alwaysColCount++;
					}
				}
				else
				{
					if ( !tempPhysBuckets.TryGetValue( bucket, out var list ) )
						tempPhysBuckets[bucket] = list = [];
					list.Add( i );
				}
			}
		}

		if ( _useStreaming )
		{
			_visBuckets = new Dictionary<(int Cx, int Cy), int[]>( tempVisBuckets.Count );
			foreach ( var (k, list) in tempVisBuckets ) _visBuckets[k] = list.ToArray();
			_physBuckets = new Dictionary<(int Cx, int Cy), int[]>( tempPhysBuckets.Count );
			foreach ( var (k, list) in tempPhysBuckets ) _physBuckets[k] = list.ToArray();
			_physKeySet = [.. _physBuckets.Keys];

			var focus = GetFocusPosition();
			if ( tempHlodCells is { Count: > 0 } )
				InitializeHlodCells( tempHlodCells, focus );

			FlushStreamingAround( focus );
			Log.Info( $"Apex Legends {MapName}: circular pooled streaming + HLOD initialized in {sw.Elapsed.TotalMilliseconds:F0}ms "
				+ $"({ActiveSceneModelCount}/{TotalEntryCount} active SceneModels [{_alwaysVisuals.Count} mega-landmarks, "
				+ $"{HlodCellCount} HLOD cells covering {_hlodCoveredProps} props, {grassTotal} grass indexed], "
				+ $"{ActivePhysicsBodyCount} PhysicsBodies, radiusScale={EffectiveRadiusScale:0.##}x)" );
		}
		else
		{
			Log.Info( $"Apex Legends {MapName}: spawned {_alwaysVisuals.Count} GPU-batched SceneModels + {alwaysColCount} prop colliders across {_alwaysBodies.Count} PhysicsBodies in {sw.Elapsed.TotalMilliseconds:F0}ms" );
		}
	}

	private Vector3 GetFocusPosition()
	{
		if ( Scene?.Camera is { IsValid: true } cam )
			return cam.WorldPosition;
		var local = ApexSceneCache.GetLocalPlayer( Scene );
		if ( local.IsValid() )
			return local.WorldPosition;
		return Vector3.Zero;
	}

	private Vector3 GetFocusForward()
	{
		if ( Scene?.Camera is { IsValid: true } cam )
			return cam.WorldRotation.Forward;
		return Vector3.Forward;
	}

	/// <summary>Immediately synchronizes all circularly streamed static-prop visuals, grass, and physics around <paramref name="worldPos"/>.</summary>
	public void FlushStreamingAround( Vector3 worldPos )
	{
		if ( !_useStreaming || _entries is null ) return;
		var scale = EffectiveRadiusScale;
		_lastPlanPos = worldPos;
		_lastCamPos = worldPos;
		_lastRadiusScale = scale;

		var plan = ComputeStreamingPlan(
			worldPos, Vector3.Zero, GetFocusForward(), scale,
			[.. _activeVis.Keys], [.. _activePhys.Keys],
			_meta, _visBuckets, _physKeySet, _workerActiveScratch,
			_createVisuals, _createPhysics );
		ApplyPlan( plan );

		while ( _visDespawnCursor < _pendingVisDespawns.Length )
		{
			var idx = _pendingVisDespawns[_visDespawnCursor++];
			if ( _activeVis.Remove( idx, out var sm ) )
				ReleaseSceneModel( _entries[idx], sm );
		}
		while ( _visSpawnCursor < _pendingVisSpawns.Length )
		{
			var idx = _pendingVisSpawns[_visSpawnCursor++];
			if ( !_activeVis.ContainsKey( idx ) )
				_activeVis[idx] = AcquireSceneModel( _entries[idx] );
		}
		while ( _pendingPhysCells.Count > 0 )
		{
			var cell = _pendingPhysCells.Dequeue();
			_pendingPhysSet.Remove( cell );
			SpawnPhysicsCellImmediate( cell );
		}
		while ( _pendingPhysDespawns.Count > 0 )
		{
			var b = _pendingPhysDespawns.Dequeue();
			if ( b.IsValid() ) b.Remove();
			_streamedBodyCount = Math.Max( 0, _streamedBodyCount - 1 );
		}

		FlushHlodAround( worldPos, scale );
	}

	private void InitializeHlodCells( Dictionary<(int Cx, int Cy, int Cz), List<int>> tempHlodCells, Vector3 focus )
	{
		_hlodCells = new List<HlodCell>( tempHlodCells.Count );
		_activeHlodSceneCount = 0;
		_hlodUploadedCount = 0;
		_hlodTotalTriangles = 0;
		_hlodDoneLogged = false;
		_hlodTimer = Stopwatch.StartNew();
		while ( _readyHlodBakes.TryDequeue( out _ ) ) { }

		var loadRadius = BaseHlodLoadRadius * EffectiveRadiusScale;
		var loadSq = loadRadius * loadRadius;

		foreach ( var (key, list) in tempHlodCells )
		{
			if ( list.Count == 0 ) continue;
			BBox? cellBounds = null;
			for ( var k = 0; k < list.Count; k++ )
			{
				var p = _entries[list[k]].Transform.Position;
				cellBounds = cellBounds?.AddPoint( p ) ?? new BBox( p, p );
			}
			var center = cellBounds!.Value.Center;
			var dx = center.x - focus.x;
			var dy = center.y - focus.y;
			var startDetailed = (dx * dx + dy * dy) <= loadSq;

			_hlodCells.Add( new HlodCell
			{
				Key = key,
				Center = center,
				PropIndices = list.ToArray(),
				State = startDetailed ? HlodCellState.DetailOnly : HlodCellState.HlodOnly,
			} );
		}

		// Sort bake order: bake distant HlodOnly cells closest to the player FIRST so the visible skyline fills in immediately,
		// and bake currently-DetailOnly cells LAST (they only need their HLOD once the player flies away).
		var bakeOrder = new List<HlodCell>( _hlodCells );
		bakeOrder.Sort( ( a, b ) =>
		{
			var aNear = a.State == HlodCellState.DetailOnly ? 1 : 0;
			var bNear = b.State == HlodCellState.DetailOnly ? 1 : 0;
			if ( aNear != bNear ) return aNear.CompareTo( bNear );
			var ad = (a.Center.x - focus.x) * (a.Center.x - focus.x) + (a.Center.y - focus.y) * (a.Center.y - focus.y);
			var bd = (b.Center.x - focus.x) * (b.Center.x - focus.x) + (b.Center.y - focus.y) * (b.Center.y - focus.y);
			return aNear == 0 ? ad.CompareTo( bd ) : bd.CompareTo( ad );
		} );

		var entries = _entries;
		var gen = _planGeneration;
		_ = GameTask.RunInThreadAsync( () =>
		{
			for ( var i = 0; i < bakeOrder.Count; i++ )
			{
				if ( _planGeneration != gen )
					return;
				var baked = BakeHlodCellWorker( bakeOrder[i], entries );
				if ( _planGeneration != gen )
					return;
				_readyHlodBakes.Enqueue( baked );
			}
		} );
	}

	private static BakedHlodCell BakeHlodCellWorker( HlodCell cell, List<ApexStaticPropEntry> entries )
	{
		var origin = cell.Center;
		var groups = new Dictionary<Material, (List<ApexModelBuilder.RigidVertex> Verts, List<int> Indices, BBox? Bounds)>();
		var outSubmeshes = new List<BakedHlodSubmesh>();
		var totalTris = 0;

		static void FlushGroup( Material mat, List<ApexModelBuilder.RigidVertex> verts, List<int> indices, BBox? bounds, List<BakedHlodSubmesh> dst )
		{
			if ( verts.Count == 0 || indices.Count < 3 || bounds is not { } b )
				return;
			dst.Add( new BakedHlodSubmesh
			{
				Material = mat,
				Vertices = verts.ToArray(),
				Indices = indices.ToArray(),
				Bounds = b,
			} );
			verts.Clear();
			indices.Clear();
		}

		var propIndices = cell.PropIndices;
		for ( var i = 0; i < propIndices.Length; i++ )
		{
			var e = entries[propIndices[i]];
			var src = e.HlodSource;
			if ( src is null ) continue;

			var t = e.Transform;
			var rot = t.Rotation;
			var submeshes = src.Submeshes;
			for ( var s = 0; s < submeshes.Length; s++ )
			{
				var sub = submeshes[s];
				var mat = src.ResolveMaterial( e.Skin, sub.MatSlot );
				if ( mat is null || sub.Vertices.Length == 0 || sub.Indices.Length < 3 )
					continue;

				if ( !groups.TryGetValue( mat, out var acc ) )
				{
					acc = (new List<ApexModelBuilder.RigidVertex>( 256 ), new List<int>( 512 ), null);
					groups[mat] = acc;
				}
				else if ( acc.Verts.Count + sub.Vertices.Length > MaxHlodMeshVerts )
				{
					FlushGroup( mat, acc.Verts, acc.Indices, acc.Bounds, outSubmeshes );
					acc.Bounds = null;
					groups[mat] = acc;
				}

				var baseVert = acc.Verts.Count;
				var bounds = acc.Bounds;
				var srcVerts = sub.Vertices;
				for ( var v = 0; v < srcVerts.Length; v++ )
				{
					var sv = srcVerts[v];
					var localPos = t.PointToWorld( sv.position ) - origin;
					var worldNorm = (rot * sv.normal).Normal;
					var tanDir = (rot * new Vector3( sv.tangent.x, sv.tangent.y, sv.tangent.z )).Normal;
					var worldTan = new Vector4( tanDir.x, tanDir.y, tanDir.z, sv.tangent.w );
					acc.Verts.Add( new ApexModelBuilder.RigidVertex( localPos, worldNorm, worldTan, sv.texcoord, sv.texcoord2, sv.color ) );
					bounds = bounds?.AddPoint( localPos ) ?? new BBox( localPos, localPos );
				}
				acc.Bounds = bounds;
				groups[mat] = acc;

				var srcIdx = sub.Indices;
				for ( var k = 0; k < srcIdx.Length; k++ )
					acc.Indices.Add( baseVert + srcIdx[k] );
				totalTris += srcIdx.Length / 3;
			}
		}

		foreach ( var (mat, acc) in groups )
			FlushGroup( mat, acc.Verts, acc.Indices, acc.Bounds, outSubmeshes );

		return new BakedHlodCell
		{
			Cell = cell,
			Origin = origin,
			Submeshes = outSubmeshes,
			TriangleCount = totalTris,
		};
	}

	private void UploadBakedHlodCell( BakedHlodCell baked )
	{
		var cell = baked.Cell;
		_hlodUploadedCount++;
		if ( !_createVisuals || Scene?.SceneWorld is null || baked.Submeshes.Count == 0 )
			return;

		var builder = Model.Builder.WithName( $"respawn/r5/hlod/{MapName}/cell_{cell.Key.Cx}_{cell.Key.Cy}_{cell.Key.Cz}.vmdl" );
		BBox? totalBounds = null;
		for ( var i = 0; i < baked.Submeshes.Count; i++ )
		{
			var sub = baked.Submeshes[i];
			var mesh = new Mesh( sub.Material );
			mesh.CreateVertexBuffer( sub.Vertices.Length, sub.Vertices );
			mesh.CreateIndexBuffer( sub.Indices.Length, sub.Indices );
			mesh.Bounds = sub.Bounds;
			builder.AddMesh( mesh );
			totalBounds = totalBounds?.AddBBox( sub.Bounds ) ?? sub.Bounds;
		}
		if ( totalBounds is { } tb )
		{
			builder.WithViewBounds( tb );
			builder.WithHullBounds( tb );
		}

		var model = builder.Create();
		if ( model is null || !model.IsValid || model.IsError )
			return;

		var focus = GetFocusPosition();
		var farCullR = BaseHlodFarCullRadius * EffectiveRadiusScale;
		var ddx = cell.Center.x - focus.x;
		var ddy = cell.Center.y - focus.y;
		var withinFarCull = (ddx * ddx + ddy * ddy) <= farCullR * farCullR;
		var showHlod = withinFarCull && (cell.State == HlodCellState.HlodOnly || cell.State == HlodCellState.TransitionToHlod);
		var sm = new SceneModel( Scene.SceneWorld, model, new Transform( baked.Origin ) );
		sm.Batchable = true;
		sm.UseAnimGraph = false;
		sm.Flags.IsStatic = true;
		sm.Flags.NeedsLightProbe = true;
		sm.Flags.NeedsEnvironmentMap = true;
		sm.Flags.CastShadows = false;
		sm.RenderingEnabled = showHlod;

		cell.HlodModel = model;
		cell.HlodScene = sm;
		cell.HlodVisible = showHlod;
		cell.TriangleCount = baked.TriangleCount;
		_hlodTotalTriangles += baked.TriangleCount;
		if ( showHlod )
			_activeHlodSceneCount++;
	}

	/// <summary>Uploads all currently finished background-baked HLOD cells to GPU immediately (for tests/teleports).</summary>
	public void UploadReadyHlodCellsImmediate()
	{
		while ( _readyHlodBakes.TryDequeue( out var baked ) )
			UploadBakedHlodCell( baked );
		CheckLogHlodComplete();
	}

	private void CheckLogHlodComplete()
	{
		if ( _hlodDoneLogged || _hlodCells is null || _hlodUploadedCount < _hlodCells.Count )
			return;
		_hlodDoneLogged = true;
		Log.Info( $"Apex Legends {MapName}: per-cell HLOD ready ({_hlodCells.Count} cells, {_hlodTotalTriangles:N0} coarse tris "
			+ $"covering {_hlodCoveredProps:N0} props in {_hlodTimer?.ElapsedMilliseconds ?? 0}ms; "
			+ $"active SceneModels={ActiveSceneModelCount} [{_activeHlodSceneCount} HLOD + {_alwaysVisuals.Count} mega-landmarks + {_activeHlodDetailVis.Count} detailed + {_activeVis.Count} near/grass])" );
	}

	private void FlushHlodAround( Vector3 focus, float scale )
	{
		if ( _hlodCells is null || _hlodCells.Count == 0 )
			return;

		UploadReadyHlodCellsImmediate();

		var loadRadius = BaseHlodLoadRadius * scale;
		var unloadRadius = BaseHlodUnloadRadius * scale;
		var farCullRadius = BaseHlodFarCullRadius * scale;
		var loadSq = loadRadius * loadRadius;
		var unloadSq = unloadRadius * unloadRadius;
		var farCullSq = farCullRadius * farCullRadius;

		for ( var i = 0; i < _hlodCells.Count; i++ )
		{
			var cell = _hlodCells[i];
			var dx = cell.Center.x - focus.x;
			var dy = cell.Center.y - focus.y;
			var dSq = dx * dx + dy * dy;

			if ( dSq <= loadSq )
			{
				// Immediately ensure all detailed props for this nearby cell are active and HLOD is hidden!
				SetHlodVisible( cell, false );
				var indices = cell.PropIndices;
				for ( var k = 0; k < indices.Length; k++ )
				{
					var idx = indices[k];
					if ( _activeHlodDetailVis.TryGetValue( idx, out var existing ) && existing.IsValid() )
					{
						existing.RenderingEnabled = true;
					}
					else
					{
						var entry = _entries[idx];
						if ( entry.Model is { IsValid: true, IsError: false } )
							_activeHlodDetailVis[idx] = AcquireSceneModel( entry, renderingEnabled: true );
					}
				}
				cell.State = HlodCellState.DetailOnly;
				cell.SpawnCursor = indices.Length;
				cell.DespawnCursor = 0;
			}
			else if ( dSq > unloadSq )
			{
				// Show HLOD (once baked and within far-cull horizon) and release any detailed props back to the reuse pool.
				SetHlodVisible( cell, dSq <= farCullSq );
				var indices = cell.PropIndices;
				for ( var k = 0; k < indices.Length; k++ )
				{
					var idx = indices[k];
					if ( _activeHlodDetailVis.Remove( idx, out var sm ) )
						ReleaseSceneModel( _entries[idx], sm );
				}
				cell.State = HlodCellState.HlodOnly;
				cell.SpawnCursor = 0;
				cell.DespawnCursor = 0;
			}
		}
	}

	private void StepHlodUploads()
	{
		if ( _hlodCells is null || _readyHlodBakes.IsEmpty )
			return;

		// During initial warmup while any distant HlodOnly cell is still waiting for its HLOD proxy,
		// upload up to 4 cells / 3.5 ms per frame so the entire horizon fills in within ~0.5 seconds.
		var hasPendingVisibleHlod = false;
		for ( var i = 0; i < _hlodCells.Count; i++ )
		{
			var c = _hlodCells[i];
			if ( c.State != HlodCellState.DetailOnly && c.HlodScene is null )
			{
				hasPendingVisibleHlod = true;
				break;
			}
		}

		var maxCells = hasPendingVisibleHlod ? 4 : 2;
		var budgetMs = hasPendingVisibleHlod ? HlodWarmupUploadBudgetMs : HlodSteadyUploadBudgetMs;
		var sw = Stopwatch.StartNew();
		var budgetTicks = (long)(budgetMs * Stopwatch.Frequency / 1000.0);
		var uploaded = 0;

		while ( uploaded < maxCells && _readyHlodBakes.TryDequeue( out var baked ) )
		{
			UploadBakedHlodCell( baked );
			uploaded++;
			if ( sw.ElapsedTicks >= budgetTicks )
				break;
		}

		CheckLogHlodComplete();
	}

	private void UpdateHlodTransitions( Vector3 focus, Vector3 vel, float scale )
	{
		if ( _hlodCells is null || _hlodCells.Count == 0 )
			return;

		var lead = vel * 0.25f;
		if ( lead.LengthSquared > 1200f * 1200f )
			lead = lead.Normal * 1200f;
		var leadX = focus.x + lead.x;
		var leadY = focus.y + lead.y;

		var loadR = BaseHlodLoadRadius * scale;
		var unloadR = BaseHlodUnloadRadius * scale;
		var farCullR = BaseHlodFarCullRadius * scale;
		var farShowR = BaseHlodFarShowRadius * scale;
		var loadSq = loadR * loadR;
		var unloadSq = unloadR * unloadR;
		var farCullSq = farCullR * farCullR;
		var farShowSq = farShowR * farShowR;

		for ( var i = 0; i < _hlodCells.Count; i++ )
		{
			var cell = _hlodCells[i];
			var dx0 = cell.Center.x - focus.x;
			var dy0 = cell.Center.y - focus.y;
			var d0Sq = dx0 * dx0 + dy0 * dy0;
			var dx1 = cell.Center.x - leadX;
			var dy1 = cell.Center.y - leadY;
			var d1Sq = dx1 * dx1 + dy1 * dy1;
			var minDistSq = MathF.Min( d0Sq, d1Sq );

			switch ( cell.State )
			{
				case HlodCellState.HlodOnly:
					if ( d0Sq <= loadSq || d1Sq <= loadSq )
					{
						cell.State = HlodCellState.TransitionToDetail;
						cell.SpawnCursor = 0;
					}
					else if ( cell.HlodVisible && minDistSq > farCullSq )
					{
						SetHlodVisible( cell, false );
					}
					else if ( !cell.HlodVisible && minDistSq <= farShowSq )
					{
						SetHlodVisible( cell, true );
					}
					break;

				case HlodCellState.DetailOnly:
					// Never drop detailed props until this cell's HLOD proxy is uploaded and valid!
					if ( d0Sq > unloadSq && d1Sq > unloadSq && cell.HlodScene is { } hs && hs.IsValid() )
					{
						// Atomic swap Detail -> HLOD on the same frame: zero vanish, zero double-draw!
						SetHlodVisible( cell, minDistSq <= farCullSq );
						var indices = cell.PropIndices;
						for ( var k = 0; k < indices.Length; k++ )
						{
							if ( _activeHlodDetailVis.TryGetValue( indices[k], out var sm ) && sm.IsValid() )
								sm.RenderingEnabled = false;
						}
						cell.State = HlodCellState.TransitionToHlod;
						cell.DespawnCursor = 0;
					}
					break;

				case HlodCellState.TransitionToDetail:
					if ( d0Sq > unloadSq && d1Sq > unloadSq )
					{
						// Player flew away before staging finished: keep HLOD on (if inside horizon) and release any staged detailed props.
						SetHlodVisible( cell, minDistSq <= farCullSq );
						var indices = cell.PropIndices;
						for ( var k = 0; k < indices.Length; k++ )
						{
							if ( _activeHlodDetailVis.TryGetValue( indices[k], out var sm ) && sm.IsValid() )
								sm.RenderingEnabled = false;
						}
						cell.State = HlodCellState.TransitionToHlod;
						cell.DespawnCursor = 0;
					}
					break;

				case HlodCellState.TransitionToHlod:
					if ( d0Sq <= loadSq || d1Sq <= loadSq )
					{
						cell.State = HlodCellState.TransitionToDetail;
						cell.SpawnCursor = 0;
					}
					break;
			}
		}
	}

	private void StepHlodTransitions( Stopwatch sw, long despawnTicks, long visTicks, Vector3 focus )
	{
		if ( _hlodCells is null || _hlodCells.Count == 0 )
			return;

		// 1. Release already-hidden TransitionToHlod detailed props back into _pool first so incoming cells reuse them immediately!
		var released = 0;
		for ( var i = 0; i < _hlodCells.Count && released < MaxVisDespawnsPerFrame && sw.ElapsedTicks < despawnTicks; i++ )
		{
			var cell = _hlodCells[i];
			if ( cell.State != HlodCellState.TransitionToHlod )
				continue;

			var indices = cell.PropIndices;
			while ( cell.DespawnCursor < indices.Length && released < MaxVisDespawnsPerFrame )
			{
				var idx = indices[cell.DespawnCursor++];
				if ( _activeHlodDetailVis.Remove( idx, out var sm ) )
				{
					ReleaseSceneModel( _entries[idx], sm );
					released++;
					if ( (released & 15) == 0 && sw.ElapsedTicks >= despawnTicks )
						break;
				}
			}
			if ( cell.DespawnCursor >= indices.Length )
			{
				cell.State = HlodCellState.HlodOnly;
				cell.DespawnCursor = 0;
			}
		}

		// 2. Stage detailed props for the closest TransitionToDetail cell; atomically flip HLOD->Detail on the exact frame it completes!
		var spawned = 0;
		while ( spawned < MaxVisSpawnsPerFrame && sw.ElapsedTicks < visTicks )
		{
			HlodCell best = null;
			var bestDistSq = float.MaxValue;
			for ( var i = 0; i < _hlodCells.Count; i++ )
			{
				var cell = _hlodCells[i];
				if ( cell.State != HlodCellState.TransitionToDetail )
					continue;
				var dx = cell.Center.x - focus.x;
				var dy = cell.Center.y - focus.y;
				var dSq = dx * dx + dy * dy;
				if ( dSq < bestDistSq )
				{
					bestDistSq = dSq;
					best = cell;
				}
			}
			if ( best is null )
				break;

			// If HLOD proxy is currently rendering, stage detailed props hidden so there is ZERO overlap/z-fighting;
			// if HLOD wasn't baked yet, show incoming detailed props right away.
			var stageHidden = best.HlodVisible;
			var indices = best.PropIndices;
			while ( best.SpawnCursor < indices.Length && spawned < MaxVisSpawnsPerFrame )
			{
				var idx = indices[best.SpawnCursor++];
				if ( _activeHlodDetailVis.TryGetValue( idx, out var existing ) && existing.IsValid() )
				{
					existing.RenderingEnabled = !stageHidden;
					continue;
				}
				var entry = _entries[idx];
				if ( entry.Model is not { IsValid: true, IsError: false } )
					continue;
				_activeHlodDetailVis[idx] = AcquireSceneModel( entry, renderingEnabled: !stageHidden );
				spawned++;
				if ( (spawned & 7) == 0 && sw.ElapsedTicks >= visTicks )
					break;
			}

			if ( best.SpawnCursor >= indices.Length )
			{
				// Atomic swap HLOD -> Detail on ONE frame: zero vanish, zero double-draw!
				SetHlodVisible( best, false );
				for ( var k = 0; k < indices.Length; k++ )
				{
					if ( _activeHlodDetailVis.TryGetValue( indices[k], out var sm ) && sm.IsValid() )
						sm.RenderingEnabled = true;
				}
				best.State = HlodCellState.DetailOnly;
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( !_useStreaming || !_spawned || _entries is null )
			return;

		var focus = GetFocusPosition();
		var scale = EffectiveRadiusScale;
		var dt = MathF.Max( Time.Delta, 0.001f );
		if ( !float.IsNaN( _lastCamPos.x ) )
		{
			var instVel = (focus - _lastCamPos) / dt;
			if ( instVel.LengthSquared < 25000f * 25000f )
				_smoothedCamVel = Vector3.Lerp( _smoothedCamVel, instVel, Math.Clamp( dt * 6f, 0.05f, 0.5f ) );
			else
				_smoothedCamVel = Vector3.Zero;
		}
		_lastCamPos = focus;

		// 1. Pick up any finished background per-prop circular plan in O(1)
		var ready = _readyPlan;
		if ( ready is not null )
		{
			_readyPlan = null;
			ApplyPlan( ready );
		}

		// 2. Kick off a background worker whenever the camera moves >= 192u OR the Q-menu radius slider changes!
		var radiusChanged = MathF.Abs( scale - _lastRadiusScale ) > 0.005f;
		if ( (radiusChanged || float.IsNaN( _lastPlanPos.x ) || focus.DistanceSquared( _lastPlanPos ) >= 192f * 192f)
			&& Interlocked.CompareExchange( ref _planInFlight, 1, 0 ) == 0 )
		{
			_lastPlanPos = focus;
			_lastRadiusScale = scale;
			var snapPos = focus;
			var snapVel = _smoothedCamVel;
			var snapFwd = GetFocusForward();
			var snapScale = scale;
			var activeVisKeys = _activeVis.Count > 0 ? new int[_activeVis.Count] : [];
			if ( activeVisKeys.Length > 0 )
				_activeVis.Keys.CopyTo( activeVisKeys, 0 );
			var activePhysKeys = _activePhys.Count > 0 ? new HashSet<(int, int)>( _activePhys.Keys ) : new HashSet<(int, int)>();
			if ( _activePhysSpawn is { } ap )
				activePhysKeys.Add( ap.Cell );

			var meta = _meta;
			var visBuckets = _visBuckets;
			var physKeys = _physKeySet;
			var scratch = _workerActiveScratch;
			var wantVis = _createVisuals;
			var wantPhys = _createPhysics;
			var gen = _planGeneration;

			_ = GameTask.RunInThreadAsync( () =>
			{
				try
				{
					var plan = ComputeStreamingPlan(
						snapPos, snapVel, snapFwd, snapScale,
						activeVisKeys, activePhysKeys,
						meta, visBuckets, physKeys, scratch,
						wantVis, wantPhys );
					if ( _planGeneration == gen )
						_readyPlan = plan;
				}
				finally
				{
					Interlocked.Exchange( ref _planInFlight, 0 );
				}
			} );
		}

		// 3. Upload background-baked HLOD cells + evaluate atomic HLOD<->Detail cell transitions
		StepHlodUploads();
		UpdateHlodTransitions( focus, _smoothedCamVel, scale );

		// 4. Micro-budgeted per-prop pooled despawns, HLOD transitions, visual activations, and physics steps (<= 0.98ms total!)
		var sw = Stopwatch.StartNew();
		var despawnTicks = (long)(DespawnBudgetMs * Stopwatch.Frequency / 1000.0);
		var visTicks = (long)(TotalVisBudgetMs * Stopwatch.Frequency / 1000.0);
		var frameTicks = (long)(TotalFrameBudgetMs * Stopwatch.Frequency / 1000.0);

		StepHlodTransitions( sw, despawnTicks, visTicks, focus );
		StepIncrementalDespawns( sw, despawnTicks );
		StepIncrementalVisualSpawns( sw, visTicks, focus, scale );
		StepIncrementalPhysicsSpawns( sw, frameTicks, focus, scale );
	}

	private static StreamingPlan ComputeStreamingPlan(
		Vector3 pos, Vector3 vel, Vector3 forward, float scale,
		int[] activeVisKeys, HashSet<(int Cx, int Cy)> activePhys,
		PropMeta[] meta, Dictionary<(int Cx, int Cy), int[]> visBuckets,
		HashSet<(int Cx, int Cy)> physKeys, bool[] activeScratch,
		bool wantVis, bool wantPhys )
	{
		// Gentle velocity lookahead so props just ahead of your flight path arrive seamlessly at the circular horizon
		var lead = vel * 0.25f;
		if ( lead.LengthSquared > 1600f * 1600f )
			lead = lead.Normal * 1600f;
		var cxPos = pos.x + lead.x;
		var cyPos = pos.y + lead.y;

		var fwd2D = new Vector2( forward.x, forward.y );
		if ( fwd2D.LengthSquared > 1e-4f ) fwd2D = fwd2D.Normal;
		else fwd2D = Vector2.Zero;

		var medLoad = BaseMediumLoadRadius * scale;
		var medUnload = BaseMediumUnloadRadius * scale;
		var nearLoad = BaseNearLoadRadius * scale;
		var nearUnload = BaseNearUnloadRadius * scale;
		var grassLoad = BaseGrassLoadRadius * scale;
		var grassUnload = BaseGrassUnloadRadius * scale;
		var physLoad = Math.Clamp( BasePhysicsLoadRadius * scale, ImmediatePhysicsRadius, 10000f );
		var physUnload = Math.Clamp( BasePhysicsUnloadRadius * scale, ImmediatePhysicsRadius + 800f, 12000f );

		var medLoadSq = medLoad * medLoad;
		var medUnloadSq = medUnload * medUnload;
		var nearLoadSq = nearLoad * nearLoad;
		var nearUnloadSq = nearUnload * nearUnload;
		var grassLoadSq = grassLoad * grassLoad;
		var grassUnloadSq = grassUnload * grassUnload;
		var physLoadSq = physLoad * physLoad;
		var physUnloadSq = physUnload * physUnload;

		int[] spawnVisArr = [];
		int[] despawnVisArr = [];

		if ( wantVis )
		{
			// Mark currently active prop indices in O(activeVisKeys.Length) + collect out-of-circle despawns!
			var despawnList = new List<int>();
			for ( var i = 0; i < activeVisKeys.Length; i++ )
			{
				var idx = activeVisKeys[i];
				activeScratch[idx] = true;
				var m = meta[idx];
				var dx0 = m.X - pos.x;
				var dy0 = m.Y - pos.y;
				var d0Sq = dx0 * dx0 + dy0 * dy0;
				var dx1 = m.X - cxPos;
				var dy1 = m.Y - cyPos;
				var d1Sq = dx1 * dx1 + dy1 * dy1;
				var uSq = m.Tier == VisTier.Medium ? medUnloadSq : (m.Tier == VisTier.Near ? nearUnloadSq : grassUnloadSq);
				if ( d0Sq > uSq && d1Sq > uSq )
					despawnList.Add( idx );
			}

			// Exact per-prop Euclidean circle scan across overlapping 1024u buckets (ZERO square chunk edges!)
			var maxBucketR = (int)MathF.Ceiling( medLoad / BucketSize ) + 1;
			var centerBx = (int)MathF.Floor( cxPos / BucketSize );
			var centerBy = (int)MathF.Floor( cyPos / BucketSize );
			var spawnScored = new List<(int Idx, float Score)>( 512 );

			for ( var bx = centerBx - maxBucketR; bx <= centerBx + maxBucketR; bx++ )
			{
				var bCenterX = (bx + 0.5f) * BucketSize;
				var bDx = bCenterX - cxPos;
				if ( MathF.Abs( bDx ) > medLoad + BucketSize ) continue;

				for ( var by = centerBy - maxBucketR; by <= centerBy + maxBucketR; by++ )
				{
					var bCenterY = (by + 0.5f) * BucketSize;
					var bDy = bCenterY - cyPos;
					var bDistSq = bDx * bDx + bDy * bDy;
					var maxCheck = medLoad + BucketSize * 0.75f;
					if ( bDistSq > maxCheck * maxCheck ) continue;
					if ( !visBuckets.TryGetValue( (bx, by), out var bucketIndices ) ) continue;

					for ( var k = 0; k < bucketIndices.Length; k++ )
					{
						var idx = bucketIndices[k];
						if ( activeScratch[idx] ) continue;
						var m = meta[idx];
						var dx = m.X - cxPos;
						var dy = m.Y - cyPos;
						var dSq = dx * dx + dy * dy;
						var lSq = m.Tier == VisTier.Medium ? medLoadSq : (m.Tier == VisTier.Near ? nearLoadSq : grassLoadSq);
						if ( dSq > lSq ) continue;

						// True distance-first priority (closest props pop in smoothly first, biased slightly ahead of camera!)
						var rdx = m.X - pos.x;
						var rdy = m.Y - pos.y;
						var dist = MathF.Sqrt( rdx * rdx + rdy * rdy + 1f );
						var dot = (rdx * fwd2D.x + rdy * fwd2D.y) / dist;
						var dirMul = 1.0f - 0.30f * Math.Clamp( dot, -0.3f, 1.0f );
						var tierBias = m.Tier == VisTier.Medium ? 0f : (m.Tier == VisTier.Near ? 120f : 320f);
						spawnScored.Add( (idx, dist * dirMul + tierBias) );
					}
				}
			}

			// Clear scratch bits back to false in O(activeVisKeys.Length)
			for ( var i = 0; i < activeVisKeys.Length; i++ )
				activeScratch[activeVisKeys[i]] = false;

			spawnScored.Sort( static ( a, b ) => a.Score.CompareTo( b.Score ) );
			spawnVisArr = new int[spawnScored.Count];
			for ( var i = 0; i < spawnScored.Count; i++ )
				spawnVisArr[i] = spawnScored[i].Idx;
			despawnVisArr = despawnList.ToArray();
		}

		var spawnPhysScored = new List<((int Cx, int Cy) Cell, float DistSq)>();
		var despawnPhys = new List<(int Cx, int Cy)>();
		if ( wantPhys )
		{
			var pBucketR = (int)MathF.Ceiling( physLoad / BucketSize ) + 1;
			var pBx = (int)MathF.Floor( pos.x / BucketSize );
			var pBy = (int)MathF.Floor( pos.y / BucketSize );
			for ( var bx = pBx - pBucketR; bx <= pBx + pBucketR; bx++ )
			{
				for ( var by = pBy - pBucketR; by <= pBy + pBucketR; by++ )
				{
					var cell = (bx, by);
					if ( !physKeys.Contains( cell ) || activePhys.Contains( cell ) ) continue;
					var wx = (bx + 0.5f) * BucketSize - pos.x;
					var wy = (by + 0.5f) * BucketSize - pos.y;
					var dSq = wx * wx + wy * wy;
					if ( dSq <= physLoadSq )
						spawnPhysScored.Add( (cell, dSq) );
				}
			}
			foreach ( var c in activePhys )
			{
				var wx = (c.Cx + 0.5f) * BucketSize - pos.x;
				var wy = (c.Cy + 0.5f) * BucketSize - pos.y;
				if ( wx * wx + wy * wy > physUnloadSq )
					despawnPhys.Add( c );
			}
			spawnPhysScored.Sort( static ( a, b ) => a.DistSq.CompareTo( b.DistSq ) );
		}

		var spawnPhys = new List<(int Cx, int Cy)>( spawnPhysScored.Count );
		for ( var i = 0; i < spawnPhysScored.Count; i++ ) spawnPhys.Add( spawnPhysScored[i].Cell );

		return new StreamingPlan
		{
			SpawnVis = spawnVisArr,
			DespawnVis = despawnVisArr,
			SpawnPhys = spawnPhys,
			DespawnPhys = despawnPhys,
		};
	}

	private void ApplyPlan( StreamingPlan plan )
	{
		_pendingVisSpawns = plan.SpawnVis ?? [];
		_visSpawnCursor = 0;
		_pendingVisDespawns = plan.DespawnVis ?? [];
		_visDespawnCursor = 0;

		if ( plan.DespawnPhys is { Count: > 0 } )
		{
			foreach ( var cell in plan.DespawnPhys )
			{
				if ( _activePhysSpawn is { } ap && ap.Cell == cell )
				{
					foreach ( var b in ap.Bodies )
						_pendingPhysDespawns.Enqueue( b );
					_activePhysSpawn = null;
				}
				if ( _activePhys.Remove( cell, out var bodies ) )
				{
					foreach ( var b in bodies )
						_pendingPhysDespawns.Enqueue( b );
				}
			}
		}

		_pendingPhysCells.Clear();
		_pendingPhysSet.Clear();
		if ( plan.SpawnPhys is { Count: > 0 } )
		{
			foreach ( var cell in plan.SpawnPhys )
			{
				if ( !_activePhys.ContainsKey( cell )
					&& !(_activePhysSpawn is { } ap && ap.Cell == cell)
					&& _pendingPhysSet.Add( cell ) )
				{
					_pendingPhysCells.Enqueue( cell );
				}
			}
		}
	}

	private void StepIncrementalDespawns( Stopwatch sw, long budgetTicks )
	{
		var deletedVis = 0;
		while ( _visDespawnCursor < _pendingVisDespawns.Length && deletedVis < MaxVisDespawnsPerFrame )
		{
			var idx = _pendingVisDespawns[_visDespawnCursor++];
			if ( _activeVis.Remove( idx, out var sm ) )
			{
				ReleaseSceneModel( _entries[idx], sm );
				deletedVis++;
				if ( (deletedVis & 15) == 0 && sw.ElapsedTicks >= budgetTicks )
					break;
			}
		}

		var deletedBodies = 0;
		while ( _pendingPhysDespawns.Count > 0 && deletedBodies < MaxPhysBodyDespawnsPerFrame && sw.ElapsedTicks < budgetTicks )
		{
			var b = _pendingPhysDespawns.Dequeue();
			if ( b.IsValid() ) b.Remove();
			_streamedBodyCount = Math.Max( 0, _streamedBodyCount - 1 );
			deletedBodies++;
		}
	}

	private void StepIncrementalVisualSpawns( Stopwatch sw, long budgetTicks, Vector3 focus, float scale )
	{
		var medMaxSq = (BaseMediumUnloadRadius * scale) * (BaseMediumUnloadRadius * scale);
		var nearMaxSq = (BaseNearUnloadRadius * scale) * (BaseNearUnloadRadius * scale);
		var grassMaxSq = (BaseGrassUnloadRadius * scale) * (BaseGrassUnloadRadius * scale);

		var spawned = 0;
		while ( _visSpawnCursor < _pendingVisSpawns.Length && spawned < MaxVisSpawnsPerFrame )
		{
			var idx = _pendingVisSpawns[_visSpawnCursor++];
			if ( _activeVis.ContainsKey( idx ) ) continue;

			// Skip if camera already flew past this prop's circular radius
			var m = _meta[idx];
			var dx = m.X - focus.x;
			var dy = m.Y - focus.y;
			var maxSq = m.Tier == VisTier.Medium ? medMaxSq : (m.Tier == VisTier.Near ? nearMaxSq : grassMaxSq);
			if ( dx * dx + dy * dy > maxSq ) continue;

			var entry = _entries[idx];
			if ( entry.Model is not { IsValid: true, IsError: false } ) continue;

			_activeVis[idx] = AcquireSceneModel( entry );
			spawned++;
			if ( (spawned & 7) == 0 && sw.ElapsedTicks >= budgetTicks )
				break;
		}
	}

	private void StepIncrementalPhysicsSpawns( Stopwatch sw, long budgetTicks, Vector3 focus, float scale )
	{
		if ( sw.ElapsedTicks >= budgetTicks )
			return;

		var physUnloadSq = Math.Clamp( BasePhysicsUnloadRadius * scale, ImmediatePhysicsRadius + 800f, 12000f );
		physUnloadSq *= physUnloadSq;
		var addedShapes = 0;

		while ( addedShapes < MaxPhysShapesPerFrame && sw.ElapsedTicks < budgetTicks )
		{
			if ( _activePhysSpawn is null )
			{
				if ( _pendingPhysCells.Count == 0 )
					break;
				var cell = _pendingPhysCells.Dequeue();
				_pendingPhysSet.Remove( cell );
				if ( _activePhys.ContainsKey( cell ) ) continue;
				var wx = (cell.Cx + 0.5f) * BucketSize - focus.x;
				var wy = (cell.Cy + 0.5f) * BucketSize - focus.y;
				if ( wx * wx + wy * wy > physUnloadSq ) continue;
				if ( !_physBuckets.TryGetValue( cell, out var indices ) || indices.Length == 0 ) continue;
				_activePhysSpawn = new IncrementalPhysSpawn
				{
					Cell = cell,
					Indices = indices,
					NextIndex = 0,
					Bodies = [],
				};
			}

			var cur = _activePhysSpawn;
			while ( cur.NextIndex < cur.Indices.Length && addedShapes < MaxPhysShapesPerFrame && sw.ElapsedTicks < budgetTicks )
			{
				var entry = _entries[cur.Indices[cur.NextIndex++]];
				if ( entry.Model is not { IsValid: true, IsError: false } ) continue;
				if ( cur.CurBody is null || cur.CurShapes >= MaxStreamShapesPerBody )
				{
					cur.CurBody = CreateStaticBody();
					cur.Bodies.Add( cur.CurBody );
					_streamedBodyCount++;
					cur.CurShapes = 0;
				}
				var n = AddPropShapesToBody( cur.CurBody, entry );
				cur.CurShapes += n;
				addedShapes += Math.Max( 1, n );
			}

			if ( cur.NextIndex >= cur.Indices.Length )
			{
				_activePhys[cur.Cell] = cur.Bodies;
				_activePhysSpawn = null;
			}
		}
	}

	private void SpawnPhysicsCellImmediate( (int Cx, int Cy) cell )
	{
		if ( _activePhys.ContainsKey( cell ) || !_physBuckets.TryGetValue( cell, out var indices ) || indices.Length == 0 )
			return;
		var bodies = new List<PhysicsBody>();
		PhysicsBody curBody = null;
		var curShapes = 0;
		for ( var i = 0; i < indices.Length; i++ )
		{
			var entry = _entries[indices[i]];
			if ( entry.Model is not { IsValid: true, IsError: false } ) continue;
			if ( curBody is null || curShapes >= MaxStreamShapesPerBody )
			{
				curBody = CreateStaticBody();
				bodies.Add( curBody );
				curShapes = 0;
			}
			curShapes += AddPropShapesToBody( curBody, entry );
		}
		_activePhys[cell] = bodies;
		_streamedBodyCount += bodies.Count;
	}

	private void ClearSpawned()
	{
		_planGeneration++;
		_readyPlan = null;

		if ( _activePhysSpawn is { } ap )
		{
			foreach ( var b in ap.Bodies )
				if ( b.IsValid() ) b.Remove();
			_activePhysSpawn = null;
		}
		while ( _pendingPhysDespawns.Count > 0 )
		{
			var b = _pendingPhysDespawns.Dequeue();
			if ( b.IsValid() ) b.Remove();
		}

		foreach ( var sm in _alwaysVisuals )
			if ( sm.IsValid() ) sm.Delete();
		_alwaysVisuals.Clear();

		foreach ( var sm in _activeVis.Values )
			if ( sm.IsValid() ) sm.Delete();
		_activeVis.Clear();

		foreach ( var sm in _activeHlodDetailVis.Values )
			if ( sm.IsValid() ) sm.Delete();
		_activeHlodDetailVis.Clear();

		while ( _readyHlodBakes.TryDequeue( out _ ) ) { }
		if ( _hlodCells is not null )
		{
			foreach ( var cell in _hlodCells )
			{
				if ( cell.HlodScene is { } hs && hs.IsValid() )
					hs.Delete();
				cell.HlodScene = null;
				cell.HlodModel = null;
				cell.HlodVisible = false;
			}
			_hlodCells = null;
		}
		_activeHlodSceneCount = 0;
		_hlodUploadedCount = 0;
		_hlodTotalTriangles = 0;
		_hlodCoveredProps = 0;
		_hlodDoneLogged = false;

		foreach ( var stack in _pool.Values )
			while ( stack.Count > 0 )
				if ( stack.Pop() is { } sm && sm.IsValid() ) sm.Delete();
		_pool.Clear();
		_pooledCount = 0;

		foreach ( var body in _alwaysBodies )
			if ( body.IsValid() ) body.Remove();
		_alwaysBodies.Clear();

		foreach ( var bodies in _activePhys.Values )
			foreach ( var body in bodies )
				if ( body.IsValid() ) body.Remove();
		_activePhys.Clear();

		_visBuckets = null;
		_physBuckets = null;
		_physKeySet = null;
		_meta = null;
		_workerActiveScratch = null;
		_pendingVisSpawns = [];
		_visSpawnCursor = 0;
		_pendingVisDespawns = [];
		_visDespawnCursor = 0;
		_pendingPhysCells.Clear();
		_pendingPhysSet.Clear();
		_streamedBodyCount = 0;
		_entries = null;
		_spawned = false;
		_lastPlanPos = new Vector3( float.NaN );
		_lastCamPos = new Vector3( float.NaN );
		_smoothedCamVel = Vector3.Zero;
		_lastRadiusScale = -1f;
		ApexSceneCache.Clear();
	}
}

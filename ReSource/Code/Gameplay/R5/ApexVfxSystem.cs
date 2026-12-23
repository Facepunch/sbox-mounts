using System;
using System.Collections.Concurrent;

namespace Respawn.R5;

/// <summary>
/// 1:1 data-driven Apex Legends <c>efct</c> v38 particle system simulator and per-frame dynamic GPU renderer.
/// Evaluates decoded Stage 0–4 operators (emitters, initializers, lifespan/movement/graph/fade/oscillator operators,
/// wind/turbulence/twist forces, and child trees) and streams Sprite/Trail/Rope layers every frame via
/// <see cref="SceneCustomObject"/> + <c>Graphics.Draw</c> using <c>shaders/respawn/r5_particle.shader</c>,
/// plus authentic 3D <c>Render models</c> and dynamic <c>Render light source</c> lights.
/// </summary>
[Title( "Apex VFX Player" ), Category( "Respawn" )]
public sealed class ApexVfxPlayer : Component
{
	private struct Particle
	{
		public Vector3 Pos;
		public Vector3 Vel;
		public Color BaseColor;
		public Color Color;
		public float BaseRadius;
		public float Radius;
		public float BaseAlpha;
		public float Alpha;
		public float AlphaAlt;
		public float BaseRoll;
		public float Roll;
		public float RollSpeed;
		public float Yaw;
		public float BaseTrailLen;
		public float TrailLen;
		public float Birth;
		public float Life;
		public int Id;
		public byte StartFrame;
	}

	private sealed class LayerRuntime
	{
		public ApexVfxParser.ApexVfxNode Node;
		public Particle[] Pool;
		public int Alive;
		public int NextId;
		public float SimTime;
		public float EmitAccum;
		public float DistAccum;
		public Vector3 LastEmitPos;
		public bool HasLastEmitPos;
		public bool BurstFired;
		public float LastBurstTime;

		public bool IsWorldSmoke;
		// Dynamic per-frame GPU batching (streamed every frame via SceneCustomObject + Graphics.Draw)
		public Material Material;
		public Vertex[] Verts;
		public ushort[] Indices;
		public int MaxQuads;
		public int QuadCount;

		// Reusable per-frame rope polyline scratch buffers (zero GC, watertight mitered joints)
		public Vector3[] RopePts;
		public Vector3[] RopeSides;
		public Vector3[] RopeNorms;
		public float[] RopeRads;
		public float[] RopeV;
		public Color32[] RopeCols;
		public bool[] RopeVis;

		// 3D Render models (Stage 2 type=135)
		public List<(GameObject Go, ModelRenderer Renderer, ApexVfxParser.ModelRendererDef Def)> ModelInstances = [];

		// Dynamic light (Stage 2 type=134)
		public PointLight Light;
	}

	private static readonly ConcurrentDictionary<string, Material> _matCache = new( StringComparer.OrdinalIgnoreCase );
	// Throttle lazy world-map VFX initialization when flying into dense POIs so 30+ emitters never spike one frame.
	private static float _lastWorldInitFrameTime = -1f;
	private static int _worldInitsThisFrame;
	private const int MaxWorldVfxInitsPerFrame = 1;

	[Property] public string EffectName { get; set; }
	[Property] public float Scale { get; set; } = 1f;
	[Property] public float MaxDuration { get; set; } = -1f;
	[Property] public bool IsWorldMapEffect { get; set; }
	[Property] public bool FirstPerson { get; set; }
	[Property] public bool Loop { get; set; } = true;
	[Property] public float WarmupSeconds { get; set; } = 1.5f;
	[Property] public Color ColorTint { get; set; } = Color.White;
	[Property] public GameObject Anchor { get; set; }
	/// <summary>When true, particles spawn at <see cref="Anchor"/> in world space and stay in world space (ideal for vehicle contrails &amp; wakes).</summary>
	[Property] public bool EmitInWorldSpace { get; set; }
	/// <summary>Optional root space (e.g. viewmodel root) so non-locked first-person particles leave real trails as <see cref="Anchor"/> moves.</summary>
	public GameObject SpaceRoot { get; set; }

	private readonly Dictionary<int, GameObject> _controlPoints = new();
	private readonly Dictionary<int, Vector3> _controlPointVectors = new();
	private readonly Dictionary<int, Vector3> _resolvedCpPos = new();
	private readonly Dictionary<int, Rotation> _resolvedCpRot = new();
	private readonly Dictionary<int, Vector3> _resolvedCpRaw = new();
	private readonly List<ApexVfxParser.SetCpPositionsOp> _setCpOps = [];
	private readonly List<LayerRuntime> _layers = [];
	private SceneCustomObject _sceneObject;
	private float _boundsExt = 384f;
	private bool _initialized;
	private bool _hasAnyModels;
	private bool _stopped;
	private float _stopElapsed;
	private float _maxDrawDist = 12000f;
	private float _age;
	private bool _sleepingFar;
	private float _nextFarCheck;

	public void SetControlPoint( int index, GameObject target )
	{
		if ( index <= 0 )
		{
			Anchor = target;
			return;
		}
		if ( target.IsValid() )
			_controlPoints[index] = target;
		else
			_controlPoints.Remove( index );
	}

	/// <summary>Sets a scalar/vector control point (e.g. CP1 throttle/banking/intensity on Trident jets &amp; contrails).</summary>
	public void SetControlPointVector( int index, Vector3 value )
	{
		_controlPointVectors[index] = value;
	}

	public void SetEmissionPaused( bool paused )
	{
		if ( paused && !_stopped ) _stopElapsed = 0f;
		_stopped = paused;
	}

	public void StopEmission( bool instant )
	{
		if ( instant )
		{
			if ( GameObject.IsValid() ) GameObject.Destroy();
			return;
		}
		if ( !_stopped ) _stopElapsed = 0f;
		_stopped = true;
		Loop = false;
	}

	private void UpdateResolvedControlPoints( List<ApexVfxParser.SetCpPositionsOp> layerOverrides = null )
	{
		_resolvedCpPos.Clear();
		_resolvedCpRot.Clear();
		_resolvedCpRaw.Clear();

		var invScale = Scale > 1e-4f ? 1f / Scale : 1f;
		var hasSpaceRoot = (SpaceRoot.IsValid() || EmitInWorldSpace) && Anchor.IsValid();
		var anchorLocal = hasSpaceRoot ? GetAnchorInLocalSpace() : global::Transform.Zero;
		_resolvedCpPos[0] = hasSpaceRoot ? anchorLocal.Position * invScale : Vector3.Zero;
		_resolvedCpRot[0] = hasSpaceRoot ? anchorLocal.Rotation : Rotation.Identity;
		_resolvedCpRaw[0] = Anchor.IsValid() ? Anchor.WorldPosition : WorldPosition;

		foreach ( var kv in _controlPointVectors )
		{
			_resolvedCpPos[kv.Key] = kv.Value;
			_resolvedCpRot[kv.Key] = Rotation.Identity;
			_resolvedCpRaw[kv.Key] = kv.Value;
		}

		var wt = GameObject.WorldTransform;
		var invWtRot = wt.Rotation.Inverse;
		foreach ( var kv in _controlPoints )
		{
			if ( !kv.Value.IsValid() ) continue;
			var localPos = wt.PointToLocal( kv.Value.WorldPosition ) * invScale;
			var localRot = invWtRot * kv.Value.WorldRotation;
			_resolvedCpPos[kv.Key] = localPos;
			_resolvedCpRot[kv.Key] = localRot;
			_resolvedCpRaw[kv.Key] = kv.Value.WorldPosition;
		}

		void EvalSetCpOps( List<ApexVfxParser.SetCpPositionsOp> ops )
		{
			if ( ops is null || ops.Count == 0 ) return;
			foreach ( var op in ops )
			{
				var headPos = _resolvedCpPos.TryGetValue( op.HeadLocation, out var hp ) ? hp : Vector3.Zero;
				var headRot = _resolvedCpRot.TryGetValue( op.HeadLocation, out var hr ) ? hr : Rotation.Identity;

				void ApplyCp( int cp, Vector3 pos )
				{
					if ( cp < 0 || cp > 16 ) return;
					if ( op.UseWorldLocation )
					{
						_resolvedCpRaw[cp] = pos;
						if ( !_controlPoints.ContainsKey( cp ) )
						{
							_resolvedCpPos[cp] = pos;
							_resolvedCpRot[cp] = Rotation.Identity;
						}
					}
					else
					{
						var local = headPos + headRot * pos;
						_resolvedCpRaw[cp] = local;
						if ( !_controlPoints.ContainsKey( cp ) )
						{
							_resolvedCpPos[cp] = local;
							_resolvedCpRot[cp] = headRot;
						}
					}
				}

				ApplyCp( op.Cp1, op.Cp1Pos );
				ApplyCp( op.Cp2, op.Cp2Pos );
				ApplyCp( op.Cp3, op.Cp3Pos );
				ApplyCp( op.Cp4, op.Cp4Pos );
			}
		}

		// Evaluate parent C_OP_SetControlPointPositions first (global CP5/CP6 colors), then layer-local overrides (CP3/CP4 blade length).
		EvalSetCpOps( _setCpOps );
		EvalSetCpOps( layerOverrides );
	}

	private bool TryGetControlPointLocal( int cpIdx, out Vector3 pos )
	{
		if ( _resolvedCpPos.TryGetValue( cpIdx, out pos ) )
			return true;
		pos = Vector3.Zero;
		return cpIdx == 0;
	}

	private Vector3 GetControlPointVector( int cpIdx )
	{
		if ( _controlPointVectors.TryGetValue( cpIdx, out var v ) ) return v;
		if ( _resolvedCpRaw.TryGetValue( cpIdx, out var r ) ) return r;
		if ( _resolvedCpPos.TryGetValue( cpIdx, out var p ) ) return p;
		return Vector3.One;
	}

	private Vector3 EvaluatePathPoint( int startCp, int endCp, int bulgeControl, float bulge, float midPoint, float t, int seed )
	{
		TryGetControlPointLocal( startCp, out var start );
		if ( !TryGetControlPointLocal( endCp, out var end ) )
			return start;

		var mid = Vector3.Lerp( start, end, Math.Clamp( midPoint, 0f, 1f ) );
		if ( bulgeControl != 0 )
		{
			var rotCp = bulgeControl == 2 ? endCp : startCp;
			var rot = _resolvedCpRot.TryGetValue( rotCp, out var r ) ? r : Rotation.Identity;
			var fwd = rot.Forward;
			var span = end - start;
			var len = span.Length;
			if ( len > 1e-4f && fwd.LengthSquared > 1e-4f )
			{
				var dir = span / len;
				var perp = 1f - MathF.Abs( Vector3.Dot( dir, fwd.Normal ) );
				mid += fwd.Normal * (len * bulge * perp);
			}
		}
		else if ( MathF.Abs( bulge ) > 1e-4f )
		{
			// Deterministic per-particle bulge jitter when BulgeControl == 0
			var s = seed * 12.9898f;
			var jx = MathF.Sin( s ) * 2f - 1f;
			var jy = MathF.Sin( s * 1.73f + 2.1f ) * 2f - 1f;
			var jz = MathF.Sin( s * 2.41f + 4.7f ) * 2f - 1f;
			mid += new Vector3( jx, jy, jz ) * bulge;
		}

		var u = 1f - t;
		return u * u * start + 2f * u * t * mid + t * t * end;
	}

	private global::Transform GetAnchorInLocalSpace()
	{
		if ( (SpaceRoot.IsValid() || EmitInWorldSpace) && Anchor.IsValid() )
			return GameObject.WorldTransform.ToLocal( Anchor.WorldTransform );
		return global::Transform.Zero;
	}

	private void SyncRootTransform()
	{
		if ( EmitInWorldSpace )
			WorldTransform = global::Transform.Zero;
		else if ( SpaceRoot.IsValid() )
			WorldTransform = SpaceRoot.WorldTransform;
		else if ( Anchor.IsValid() )
			WorldTransform = Anchor.WorldTransform;
	}

	private static ApexAssets Assets => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( EffectName ) )
			return;
		if ( !IsWorldMapEffect )
			Initialize();
	}

	private static bool IsSmokeOrFogName( string name ) =>
		!string.IsNullOrEmpty( name ) && (
			name.Contains( "steam", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "smoke", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "fog", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "mist", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "haze", StringComparison.OrdinalIgnoreCase ));

	/// <summary>
	/// Pre-warms a world-map EFCT tree, its particle materials, and any embedded 3D effect models during map load
	/// so flying into new POIs never stalls a live frame on RPak decompression or shader/texture uploads.
	/// </summary>
	internal static void PreloadWorldEffect( ApexAssets assets, string effectName )
	{
		if ( assets is null || string.IsNullOrWhiteSpace( effectName ) )
			return;
		var tree = assets.LoadEffectTree( effectName );
		if ( tree is null || !tree.HasAnyRenderable() )
			return;

		var flat = new List<ApexVfxParser.ApexVfxNode>();
		var dummyCp = new List<ApexVfxParser.SetCpPositionsOp>();
		FlattenTree( tree, flat, dummyCp );
		var fxSmoke = IsSmokeOrFogName( effectName );
		foreach ( var node in flat )
		{
			if ( node.IsRefract && node.RefractNormalTexture is null && node.Models.Count == 0 && !node.HasLight )
				continue;
			foreach ( var mdef in node.Models )
				assets.LoadEffectModel( mdef.ModelPath );
			if ( node.RenderKind is ApexVfxParser.RenderKind.Sprites or ApexVfxParser.RenderKind.Trail or ApexVfxParser.RenderKind.Rope or ApexVfxParser.RenderKind.Ribbon
				&& (node.SpriteTexture is not null || (node.IsRefract && node.RefractNormalTexture is not null)) )
			{
				var isWorldSmoke = node.RenderKind == ApexVfxParser.RenderKind.Sprites && !node.IsRefract
					&& (fxSmoke || IsSmokeOrFogName( node.Name ));
				GetOrCreateParticleMaterial( node, firstPerson: false, isWorldSmoke: isWorldSmoke );
			}
		}
	}

	private void Initialize()
	{
		if ( _initialized ) return;
		_initialized = true;
		SyncRootTransform();

		var assets = Assets;
		if ( assets is null ) return;
		var tree = assets.LoadEffectTree( EffectName );
		if ( tree is null || !tree.HasAnyRenderable() ) return;

		var flat = new List<ApexVfxParser.ApexVfxNode>();
		_setCpOps.Clear();
		FlattenTree( tree, flat, _setCpOps );
		if ( flat.Count == 0 ) return;
		UpdateResolvedControlPoints();

		var maxDist = 2500f;
		var hasAnySprites = false;
		var maxExt = 256f;
		var fxSmoke = IsWorldMapEffect && !FirstPerson && IsSmokeOrFogName( EffectName );
		foreach ( var node in flat )
		{
			if ( node.IsRefract && node.RefractNormalTexture is null && node.Models.Count == 0 && !node.HasLight )
				continue;

			maxDist = MathF.Max( maxDist, node.MaxDrawDistance );
			var isWorldSmoke = IsWorldMapEffect && !FirstPerson && node.RenderKind == ApexVfxParser.RenderKind.Sprites
				&& !node.IsRefract && (fxSmoke || IsSmokeOrFogName( node.Name ));
			var maxCap = node.RenderKind == ApexVfxParser.RenderKind.Model
				? 8
				: (isWorldSmoke && node.RadiusMax >= 140f ? 20 : 96);
			var cap = Math.Clamp( node.MaxParticles, 1, maxCap );
			var rt = new LayerRuntime
			{
				Node = node,
				Pool = new Particle[cap],
				IsWorldSmoke = isWorldSmoke,
			};

			if ( node.Models.Count > 0 )
			{
				_hasAnyModels = true;
				foreach ( var mdef in node.Models )
				{
					var mdl = assets.LoadEffectModel( mdef.ModelPath );
					if ( mdl is null ) continue;
					var mgo = new GameObject( true, $"vfx_mdl_{node.Name}" )
					{
						Parent = GameObject,
						LocalPosition = Vector3.Zero,
						LocalRotation = mdef.LocalAngles.ToRotation(),
					};
					var mr = mgo.AddComponent<ModelRenderer>();
					mr.Model = mdl;
					if ( mdef.Skin > 0 )
						mr.MaterialGroup = $"Skin {mdef.Skin}";
					mr.RenderType = ModelRenderer.ShadowRenderType.Off;
					if ( FirstPerson )
					{
						mr.RenderOptions.Game = false;
						mr.RenderOptions.Overlay = true;
					}
					rt.ModelInstances.Add( (mgo, mr, mdef) );
				}
			}

			if ( node.RenderKind is ApexVfxParser.RenderKind.Sprites or ApexVfxParser.RenderKind.Trail or ApexVfxParser.RenderKind.Rope or ApexVfxParser.RenderKind.Ribbon
				&& (node.SpriteTexture is not null || (node.IsRefract && node.RefractNormalTexture is not null)) )
			{
				hasAnySprites = true;
				var mat = GetOrCreateParticleMaterial( node, FirstPerson, isWorldSmoke );
				var subdiv = Math.Clamp( node.RopeSubdivCount, 1, 6 );
				var maxQuads = node.RenderKind is ApexVfxParser.RenderKind.Rope or ApexVfxParser.RenderKind.Ribbon
					? Math.Clamp( Math.Max( cap + 8, 24 ) * subdiv, 24, 512 )
					: cap;
				rt.Material = mat;
				rt.MaxQuads = maxQuads;
				rt.Verts = new Vertex[maxQuads * 4];
				rt.Indices = new ushort[maxQuads * 6];
				for ( var q = 0; q < maxQuads; q++ )
				{
					var v = (ushort)(q * 4);
					var i = q * 6;
					rt.Indices[i] = v;
					rt.Indices[i + 1] = (ushort)(v + 1);
					rt.Indices[i + 2] = (ushort)(v + 2);
					rt.Indices[i + 3] = v;
					rt.Indices[i + 4] = (ushort)(v + 2);
					rt.Indices[i + 5] = (ushort)(v + 3);
				}
				var ext = MathF.Max( 384f, MathF.Max( node.BoundsMin.Length, node.BoundsMax.Length ) + node.RadiusMax * 2f ) * MathF.Max( Scale, 1f );
				maxExt = MathF.Max( maxExt, ext );
			}

			if ( node.HasLight && !FirstPerson )
			{
				var lgo = new GameObject( true, $"vfx_light_{node.Name}" ) { Parent = GameObject };
				var pt = lgo.AddComponent<PointLight>();
				pt.Shadows = false;
				pt.Radius = Math.Clamp( node.ConstantRadius * node.LightRadiusScale * 6f, 96f, 900f );
				pt.LightColor = node.ConstantColor * Math.Clamp( node.LightIntensity * 1.1f, 0.3f, 4.0f );
				rt.Light = pt;
			}

			if ( rt.Material is not null || rt.ModelInstances.Count > 0 || rt.Light is not null )
				_layers.Add( rt );
		}

		_boundsExt = maxExt;
		if ( hasAnySprites && Scene?.SceneWorld is { } world )
		{
			_sceneObject = new SceneCustomObject( world )
			{
				Transform = global::Transform.Zero,
				Bounds = new BBox( WorldPosition - new Vector3( _boundsExt ), WorldPosition + new Vector3( _boundsExt ) ),
				Batchable = false,
				RenderOverride = RenderParticles,
			};
			_sceneObject.Flags.CastShadows = false;
			_sceneObject.Flags.IsTranslucent = true;
			_sceneObject.Flags.IsOpaque = false;
			_sceneObject.Flags.IsStatic = false;
			if ( FirstPerson )
			{
				_sceneObject.Flags.ExcludeGameLayer = true;
				_sceneObject.Flags.OverlayLayer = true;
			}
		}

		// Clamp ambient sprite draw distance for BR performance; keep landmark 3D model effects visible far away!
		_maxDrawDist = _hasAnyModels
			? Math.Clamp( maxDist, 8000f, 48000f )
			: Math.Clamp( maxDist, 1800f, 11000f );

		// Warmup steady-state ambient effects (capped to <= 16 lightweight ticks so POI activation never hitches).
		var warm = IsWorldMapEffect ? Math.Clamp( WarmupSeconds, 0f, 1.0f ) : 0f;
		if ( warm > 0f )
		{
			const float step = 1f / 15f;
			var ticks = Math.Min( 16, Math.Max( 1, (int)(warm / step) ) );
			for ( var t = 0; t < ticks; t++ )
				StepAll( step );
		}
		else
		{
			StepAll( 1f / 60f );
		}
	}

	private static void FlattenTree( ApexVfxParser.ApexVfxNode node, List<ApexVfxParser.ApexVfxNode> output, List<ApexVfxParser.SetCpPositionsOp> setCpOps )
	{
		if ( node.SetCpPositions.Count > 0 && node.Children.Count > 0 )
			setCpOps.AddRange( node.SetCpPositions );
		if ( node.RenderKind != ApexVfxParser.RenderKind.None || node.Models.Count > 0 || node.HasLight )
			output.Add( node );
		foreach ( var c in node.Children )
			FlattenTree( c, output, setCpOps );
	}

	private static Material GetOrCreateParticleMaterial( ApexVfxParser.ApexVfxNode node, bool firstPerson, bool isWorldSmoke = false )
	{
		var key = $"{node.Guid:X16}_{(node.IsRefract ? "ref" : node.IsAdditive ? "add" : "tr")}{(firstPerson ? "_fp" : "")}{(isWorldSmoke ? "_smk" : "")}";
		return _matCache.GetOrAdd( key, _ =>
		{
			var mat = Material.Create( $"respawn/r5/vfx_mat/{key}.vmat", "shaders/respawn/r5_particle.shader", anonymous: false );
			var usePureAdditive = node.IsAdditive && !node.IsRefract && node.AdditiveBlendWeight <= 0.001f;
			mat.SetFeature( usePureAdditive ? "F_ADDITIVE" : "F_TRANSLUCENT", 1 );
			if ( node.IsRefract && node.RefractNormalTexture is not null )
				mat.SetFeature( "F_REFRACT", 1 );
			mat.SetFeature( "F_DOUBLE_SIDED", 1 );
			mat.Set( "g_tColor", node.SpriteTexture ?? Texture.White );
			mat.Set( "g_tRamp", node.RampTexture ?? Texture.White );
			mat.Set( "g_tAlbedoMultiply", node.AlbedoMultiplyTexture ?? Texture.White );
			mat.Set( "g_tRefractNormal", node.RefractNormalTexture ?? Texture.White );
			mat.Set( "g_flHasRamp", node.RampTexture is not null ? 1f : 0f );
			mat.Set( "g_flHasAlbedoMultiply", node.AlbedoMultiplyTexture is not null ? 1f : 0f );
			mat.Set( "g_flHasFlipbookBlend", node.SpriteFrames > 1 && !node.IsRefract ? 1f : 0f );
			mat.Set( "g_flRefractMode", node.IsRefract && node.RefractNormalTexture is not null ? 1f : 0f );
			var ob = Math.Clamp( node.Overbright, 0.1f, 64f );
			if ( ob > 1.5f )
				ob = 1.5f + MathF.Log2( 1f + (ob - 1.5f) * 0.75f ) * 1.15f;
			mat.Set( "g_flOverbright", Math.Clamp( ob, 0.1f, 6f ) );
			mat.Set( "g_flAlphaFromLuma", node.AlphaFromLuma ? 1f : 0f );
			mat.Set( "g_flMultiplyAlpha", node.MultiplyAlpha ? 1f : 0f );
			mat.Set( "g_flAdditiveBlendWeight", Math.Clamp( node.AdditiveBlendWeight, 0f, 1f ) );
			var feather = Math.Clamp( node.DepthFeatherScale, 0f, 4f );
			if ( !firstPerson && !node.IsRefract && (isWorldSmoke || (!node.IsAdditive && node.RadiusMax >= 64f)) )
			{
				// Guarantee soft depth feathering on large world smoke/steam/fog cards so they never slice razor-sharp edges into floors/walls.
				var minFeather = 1f / Math.Clamp( MathF.Max( node.RadiusMax, 64f ) * 0.42f, 24f, 88f );
				if ( feather < 0.0005f || feather > 0.08f )
					feather = minFeather;
				else
					feather = MathF.Min( feather, minFeather );
			}
			mat.Set( "g_flDepthFeatherScale", firstPerson ? 0f : feather );
			mat.Set( "g_flAlphaErosion", Math.Clamp( MathF.Max( node.AlphaErosion, node.SpriteAlphaErosion ), 0f, 0.999f ) );
			mat.Set( "g_flAlphaTestRef", Math.Clamp( node.AlphaTestRef, 0f, 0.99f ) );
			mat.Set( "g_vUv1RotScale", node.Uv1RotScale );
			mat.Set( "g_vUv1Translate", node.Uv1Translate );
			mat.Set( "g_vUv2RotScale", node.Uv2RotScale );
			mat.Set( "g_vUv2Translate", node.Uv2Translate );
			mat.Set( "g_vAlphaEdgeFade", node.AlphaEdgeFade );
			mat.Set( "g_vAlphaDistFade", node.AlphaDistFade );
			mat.Set( "g_flFogEnabled", firstPerson ? 0f : 1f );
			return mat;
		} );
	}

	private void StepAll( float dt )
	{
		if ( _stopped ) _stopElapsed += dt;
		var baseResolved = false;
		foreach ( var layer in _layers )
		{
			if ( layer.Node.SetCpPositions.Count > 0 )
			{
				UpdateResolvedControlPoints( layer.Node.SetCpPositions );
				baseResolved = false;
			}
			else if ( !baseResolved )
			{
				UpdateResolvedControlPoints();
				baseResolved = true;
			}
			StepLayer( layer, dt );
		}
	}

	private void StepLayer( LayerRuntime rt, float dt )
	{
		var n = rt.Node;
		rt.SimTime += dt;

		// 1. EMIT NEW PARTICLES (Stage 3)
		if ( !_stopped && rt.SimTime >= n.EmitStartTime )
		{
			if ( n.AlsoEmitInitialBurst && !rt.BurstFired )
			{
				rt.BurstFired = true;
				var initCount = Math.Clamp( n.EmitBurstMax, 1, rt.Pool.Length - rt.Alive );
				for ( var i = 0; i < initCount && rt.Alive < rt.Pool.Length; i++ )
					SpawnParticle( rt );
			}

			var inWindow = n.EmitDuration <= 0f || rt.SimTime <= n.EmitStartTime + n.EmitDuration;
			if ( n.EmitterKind == ApexVfxParser.EmitterKind.Instantaneous )
			{
				if ( !rt.BurstFired || (Loop && rt.Alive == 0 && rt.SimTime - rt.LastBurstTime >= MathF.Max( 0.25f, n.LifeMax )) )
				{
					rt.BurstFired = true;
					rt.LastBurstTime = rt.SimTime;
					var count = n.EmitBurstMin >= n.EmitBurstMax
						? n.EmitBurstMax
						: Random.Shared.Int( n.EmitBurstMin, n.EmitBurstMax );
					for ( var i = 0; i < count && rt.Alive < rt.Pool.Length; i++ )
						SpawnParticle( rt );
				}
			}
			else if ( inWindow && n.EmitterKind is ApexVfxParser.EmitterKind.Continuous or ApexVfxParser.EmitterKind.Noise )
			{
				var rate = n.EmitterKind == ApexVfxParser.EmitterKind.Noise
					? Random.Shared.Float( n.EmitRate, n.EmitRateMax )
					: n.EmitRate;
				if ( n.EmitScaleCp >= 0 )
				{
					var scVec = GetControlPointVector( n.EmitScaleCp );
					var sc = n.EmitScaleCpField switch { 1 => scVec.y, 2 => scVec.z, _ => scVec.x };
					rate *= Math.Clamp( sc, 0f, 16f );
				}
				rt.EmitAccum += rate * dt;
				var toSpawn = Math.Min( (int)rt.EmitAccum, rt.Pool.Length - rt.Alive );
				rt.EmitAccum -= MathF.Floor( rt.EmitAccum );
				for ( var i = 0; i < toSpawn; i++ )
					SpawnParticle( rt );
			}
			else if ( n.EmitterKind == ApexVfxParser.EmitterKind.MaintainCount )
			{
				var want = Math.Min( n.MaintainCount, rt.Pool.Length );
				while ( rt.Alive < want )
					SpawnParticle( rt );
			}
			else if ( n.EmitterKind == ApexVfxParser.EmitterKind.Distance )
			{
				var curPos = Anchor.IsValid() ? Anchor.WorldPosition : WorldPosition;
				if ( !rt.HasLastEmitPos )
				{
					rt.LastEmitPos = curPos;
					rt.HasLastEmitPos = true;
					if ( rt.Alive < rt.Pool.Length )
						SpawnParticle( rt );
				}
				else
				{
					var moved = curPos.Distance( rt.LastEmitPos );
					rt.LastEmitPos = curPos;
					rt.DistAccum += moved;
					var stepDist = MathF.Max( 0.5f, n.EmitDistance * Scale );
					var toSpawn = Math.Min( (int)(rt.DistAccum / stepDist), Math.Min( 8, rt.Pool.Length - rt.Alive ) );
					rt.DistAccum -= MathF.Floor( rt.DistAccum / stepDist ) * stepDist;
					for ( var i = 0; i < toSpawn; i++ )
						SpawnParticle( rt );
				}
			}
			else if ( n.EmitterKind == ApexVfxParser.EmitterKind.None && !rt.BurstFired )
			{
				rt.BurstFired = true;
				var count = Math.Clamp( Math.Max( 1, n.InitialParticles ), 1, rt.Pool.Length );
				for ( var i = 0; i < count && rt.Alive < rt.Pool.Length; i++ )
					SpawnParticle( rt );
			}
		}

		// 2. UPDATE ACTIVE PARTICLES (Stage 1 Operators + Stage 4 Forces)
		var dragDecay = n.MovementBasic && n.Drag > 0f ? MathF.Exp( -n.Drag * dt ) : 1f;
		var iIdx = 0;
		while ( iIdx < rt.Alive )
		{
			ref var p = ref rt.Pool[iIdx];
			var age = rt.SimTime - p.Birth;
			if ( n.LifespanDecay && age >= p.Life )
			{
				// For looping 3D model landmarks (Fight Night barrier, Phase Driver holo, portal inner ring), keep alive!
				if ( Loop && n.Models.Count > 0 && n.EmitterKind == ApexVfxParser.EmitterKind.Instantaneous )
				{
					p.Birth = rt.SimTime;
					age = 0f;
				}
				else
				{
					rt.Alive--;
					if ( iIdx < rt.Alive )
					{
						// Preserve chronological vertex order for Rope/Ribbon strips so they never fold across dead indices.
						if ( n.RenderKind is ApexVfxParser.RenderKind.Rope or ApexVfxParser.RenderKind.Ribbon )
							Array.Copy( rt.Pool, iIdx + 1, rt.Pool, iIdx, rt.Alive - iIdx );
						else
							rt.Pool[iIdx] = rt.Pool[rt.Alive];
					}
					continue;
				}
			}

			var frac = p.Life > 1e-4f ? Math.Clamp( age / p.Life, 0f, 1f ) : 0f;

			// Forces (Stage 4)
			if ( n.HasTwist && MathF.Abs( n.TwistForce ) > 1e-4f )
			{
				var axis = n.TwistAxis.LengthSquared > 1e-5f ? n.TwistAxis.Normal : Vector3.Up;
				var radial = p.Pos;
				if ( radial.LengthSquared > 1e-4f )
					p.Vel += Vector3.Cross( radial.Normal, axis ) * (n.TwistForce * dt);
			}
			if ( n.HasRandomForce )
			{
				p.Vel += new Vector3(
					Random.Shared.Float( n.RandomForceMin.x, n.RandomForceMax.x ),
					Random.Shared.Float( n.RandomForceMin.y, n.RandomForceMax.y ),
					Random.Shared.Float( n.RandomForceMin.z, n.RandomForceMax.z ) ) * dt;
			}
			if ( n.HasWindForce )
			{
				// Steady + gently gusting wind along the emitter's local forward axis (+X) so *_wind dust/smoke/leaves drift naturally.
				var gust = 0.65f + 0.35f * MathF.Sin( rt.SimTime * 0.7f + p.Id * 0.43f );
				var windSpd = Math.Clamp( n.WindMaxSpeed * 10f, 35f, 180f ) * gust;
				var target = new Vector3( windSpd, MathF.Sin( rt.SimTime * 0.45f + p.Id ) * 14f, 0f );
				p.Vel += (target - p.Vel) * Math.Clamp( n.WindScale * dt * 1.25f, 0f, 1f );
			}
			if ( n.HasTurbulence )
			{
				var seed = rt.SimTime * 2.2f + p.Id * 1.73f;
				p.Vel += new Vector3(
					MathF.Sin( seed ),
					MathF.Cos( seed * 1.31f ),
					MathF.Sin( seed * 0.77f + 1.1f ) ) * (n.TurbulenceScale * 28f * dt);
			}
			if ( n.HasPullForce && MathF.Abs( n.PullForce ) > 1e-4f )
			{
				var toOrigin = -p.Pos;
				var d = toOrigin.Length;
				if ( d > 1e-3f )
				{
					var fall = n.PullFalloff > 1e-3f ? 1f / MathF.Pow( MathF.Max( 1f, d * 0.05f ), n.PullFalloff ) : 1f;
					p.Vel += (toOrigin / d) * (n.PullForce * fall * dt);
				}
			}
			if ( n.HasVortexForce )
			{
				var rad = p.Pos.WithZ( 0f );
				if ( rad.LengthSquared > 1e-4f )
				{
					var tang = Vector3.Cross( Vector3.Up, rad.Normal );
					p.Vel += tang * (n.VortexSpeed * dt);
				}
				if ( MathF.Abs( n.VortexVertical ) > 1e-4f )
					p.Vel += Vector3.Up * (n.VortexVertical * dt);
			}

			// Movement Basic (Stage 1 type=55)
			if ( n.MovementBasic )
			{
				p.Vel += n.Gravity * dt;
				p.Vel *= dragDecay;
				p.Pos += p.Vel * dt;
			}
			else if ( !n.LockToCp && p.Vel.LengthSquared > 1e-5f )
			{
				p.Pos += p.Vel * dt;
			}

			// Movement Rotate Particle Around Axis (Stage 1 type=66 — spinning portal rings & vortexes)
			foreach ( var rotOp in n.RotateAroundAxes )
			{
				TryGetControlPointLocal( rotOp.Cp, out var cpCenter );
				var q = Rotation.FromAxis( rotOp.Axis, rotOp.RotRateDeg * dt );
				p.Pos = cpCenter + q * (p.Pos - cpCenter);
				if ( p.Vel.LengthSquared > 1e-5f )
					p.Vel = q * p.Vel;
			}

			// Maintain Sequential Path (Stage 1 type=62 — beams, lightning, plasma saber ropes!)
			if ( n.MaintainPath is { } mp && TryGetControlPointLocal( mp.EndCp, out _ ) )
			{
				var count = mp.UseParticleCount ? MathF.Max( 2f, rt.Alive ) : MathF.Max( 2f, mp.NumToAssign );
				var idx = mp.Loop ? (iIdx % (int)MathF.Round( count )) : Math.Min( iIdx, (int)MathF.Round( count ) - 1 );
				var tPath = idx / MathF.Max( 1f, count - 1f );
				var pathPos = EvaluatePathPoint( mp.StartCp, mp.EndCp, mp.BulgeControl, mp.Bulge, mp.MidPoint, tPath, p.Id );
				if ( mp.CohesionStrength >= 0.999f || mp.MaxDistance <= 1e-4f )
				{
					p.Pos = pathPos;
				}
				else
				{
					var off = p.Pos - pathPos;
					var d = off.Length;
					if ( d > 1e-4f )
					{
						var kept = MathF.Min( d, mp.MaxDistance ) * (1f - mp.CohesionStrength);
						p.Pos = pathPos + (off / d) * kept;
					}
					else
					{
						p.Pos = pathPos;
					}
				}
			}

			// Stage 5 Constraints (Constrain Distance S5:15, Constrain Box S5:17)
			if ( n.HasConstrainDist )
			{
				var len = p.Pos.Length;
				if ( len > n.ConstrainDistMax && len > 1e-4f )
					p.Pos *= n.ConstrainDistMax / len;
				else if ( len < n.ConstrainDistMin && len > 1e-4f )
					p.Pos *= n.ConstrainDistMin / len;
			}
			if ( n.HasConstrainBox )
			{
				p.Pos = new Vector3(
					Math.Clamp( p.Pos.x, MathF.Min( n.ConstrainBoxMin.x, n.ConstrainBoxMax.x ), MathF.Max( n.ConstrainBoxMin.x, n.ConstrainBoxMax.x ) ),
					Math.Clamp( p.Pos.y, MathF.Min( n.ConstrainBoxMin.y, n.ConstrainBoxMax.y ), MathF.Max( n.ConstrainBoxMin.y, n.ConstrainBoxMax.y ) ),
					Math.Clamp( p.Pos.z, MathF.Min( n.ConstrainBoxMin.z, n.ConstrainBoxMax.z ), MathF.Max( n.ConstrainBoxMin.z, n.ConstrainBoxMax.z ) ) );
			}

			// Rotation spin
			p.BaseRoll += (p.RollSpeed + n.SpinRollDeg) * dt;
			p.Yaw += n.SpinYawDeg * dt;

			// Reset per-tick modulated channels from initial values before evaluating curves/ramps
			p.Radius = p.BaseRadius;
			p.Alpha = p.BaseAlpha;
			p.AlphaAlt = 1f;
			p.Color = p.BaseColor;
			p.Roll = p.BaseRoll;
			p.TrailLen = p.BaseTrailLen;

			// Radius Scale (Stage 1 type=100)
			foreach ( var rs in n.RadiusScales )
			{
				if ( rs.EndTime > rs.StartTime && frac >= rs.StartTime && frac <= rs.EndTime )
				{
					var t = (frac - rs.StartTime) / (rs.EndTime - rs.StartTime);
					if ( rs.EaseInOut ) t = t * t * (3f - 2f * t);
					else if ( rs.Bias > 0.01f && rs.Bias < 0.99f && MathF.Abs( rs.Bias - 0.5f ) > 1e-3f )
					{
						var k = 1f / rs.Bias - 2f;
						t /= 1f + k * (1f - t);
					}
					p.Radius = p.BaseRadius * MathX.Lerp( rs.StartScale, rs.EndScale, t );
				}
			}

			// Lerp Scalar (Stage 1 type=40 — C_OP_LerpScalar)
			foreach ( var ls in n.LerpScalars )
			{
				if ( ls.EndTime > ls.StartTime && frac >= ls.StartTime )
				{
					var t = Math.Clamp( (frac - ls.StartTime) / (ls.EndTime - ls.StartTime), 0f, 1f );
					switch ( ls.OutputField )
					{
						case 3: p.Radius = MathX.Lerp( p.Radius, ls.OutputValue, t ); break;
						case 7: p.Alpha = MathX.Lerp( p.Alpha, ls.OutputValue, t ); break;
						case 10: p.TrailLen = MathX.Lerp( p.TrailLen, ls.OutputValue, t ); break;
						case 16: p.AlphaAlt = MathX.Lerp( p.AlphaAlt, ls.OutputValue, t ); break;
					}
				}
			}

			// Alpha Fade Simple / Decay (Stage 1 types 0, 2, 3, 4, 5)
			if ( n.AlphaFadeInSimple > 1e-4f && frac < n.AlphaFadeInSimple )
				p.Alpha *= frac / n.AlphaFadeInSimple;
			if ( n.AlphaFadeOutSimple > 1e-4f && frac > 1f - n.AlphaFadeOutSimple )
				p.Alpha *= Math.Clamp( (1f - frac) / n.AlphaFadeOutSimple, 0f, 1f );
			if ( n.AlphaFadeDecay is { } afd )
			{
				var aMult = 1f;
				if ( afd.EndFadeIn > afd.StartFadeIn && frac < afd.EndFadeIn )
					aMult *= MathX.Lerp( afd.StartAlpha, 1f, Math.Clamp( (frac - afd.StartFadeIn) / (afd.EndFadeIn - afd.StartFadeIn), 0f, 1f ) );
				if ( afd.EndFadeOut > afd.StartFadeOut && frac > afd.StartFadeOut )
					aMult *= MathX.Lerp( 1f, afd.EndAlpha, Math.Clamp( (frac - afd.StartFadeOut) / (afd.EndFadeOut - afd.StartFadeOut), 0f, 1f ) );
				p.Alpha *= aMult;
			}

			// Color Fade (Stage 1 type=11)
			foreach ( var cf in n.ColorFades )
			{
				if ( cf.EndTime > cf.StartTime && frac >= cf.StartTime )
				{
					var t = Math.Clamp( (frac - cf.StartTime) / (cf.EndTime - cf.StartTime), 0f, 1f );
					if ( cf.EaseInOut ) t = t * t * (3f - 2f * t);
					p.Color = Color.Lerp( p.Color, cf.TargetColor, t );
				}
			}

			// Graph Scalar curves (Stage 1 type=33 — 447 uses across Olympus!)
			foreach ( var gs in n.GraphScalars )
			{
				var v = gs.Evaluate( age, p.Life );
				switch ( gs.OutputField )
				{
					case 3: // Radius
						p.Radius = gs.OutputOp == 1 ? p.Radius * v : (gs.OutputOp == 2 ? p.Radius + v : v);
						break;
					case 7: // Alpha
						p.Alpha = gs.OutputOp == 1 ? p.Alpha * v : (gs.OutputOp == 2 ? p.Alpha + v : v);
						break;
					case 16: // Alpha Alternate
						p.AlphaAlt = gs.OutputOp == 1 ? p.AlphaAlt * v : (gs.OutputOp == 2 ? p.AlphaAlt + v : v);
						break;
					case 10: // Trail Length
						p.TrailLen = gs.OutputOp == 1 ? p.TrailLen * v : (gs.OutputOp == 2 ? p.TrailLen + v : v);
						break;
					case 4: // Roll
						p.Roll = gs.OutputOp == 1 ? p.Roll * v : (gs.OutputOp == 2 ? p.Roll + v : v);
						break;
				}
			}

			// Graph Vector curves (Stage 1 type=34)
			foreach ( var gv in n.GraphVectors )
			{
				var v = gv.Evaluate( age, p.Life );
				if ( gv.OutputField == 6 ) // Color
				{
					var c = new Color( Math.Clamp( v.x, 0f, 4f ), Math.Clamp( v.y, 0f, 4f ), Math.Clamp( v.z, 0f, 4f ), 1f );
					p.Color = gv.OutputOp == 1 ? new Color( p.Color.r * c.r, p.Color.g * c.g, p.Color.b * c.b, 1f ) : c;
				}
			}

			// Oscillate Scalar (Stage 1 type=76)
			foreach ( var osc in n.Oscillators )
			{
				var freq = (osc.FreqMin + osc.FreqMax) * 0.5f;
				var rate = (osc.RateMin + osc.RateMax) * 0.5f;
				var wave = MathF.Sin( (osc.Proportional ? frac : age) * freq * MathF.Tau + osc.Phase * MathF.Tau + p.Id );
				if ( osc.Field == 7 ) p.Alpha = Math.Clamp( p.Alpha + wave * rate * 0.5f, 0f, 1f );
				else if ( osc.Field == 3 ) p.Radius = MathF.Max( 0.05f, p.Radius + wave * rate * 0.5f );
			}

			// Remap Scalar (Stage 1 type=128 — age/field -> alpha/radius taper)
			foreach ( var rm in n.ScalarRemaps )
			{
				var input = rm.InputField == 8 ? age : frac;
				if ( rm.AbsInput ) input = MathF.Abs( input );
				var u = Math.Clamp( (input - rm.InputMin) / MathF.Max( 1e-4f, rm.InputMax - rm.InputMin ), 0f, 1f );
				var v = MathX.Lerp( rm.OutputMin, rm.OutputMax, u );
				if ( rm.OutputField == 3 ) p.Radius = rm.ScaleInitial ? p.BaseRadius * v : v;
				else if ( rm.OutputField == 7 ) p.Alpha = rm.ScaleInitial ? p.BaseAlpha * v : v;
				else if ( rm.OutputField == 16 ) p.AlphaAlt = rm.ScaleInitial ? p.AlphaAlt * v : v;
			}

			// Remap Control Point to Scalar (Stage 1 type=108 — C_OP_RemapCPtoScalar: CP throttle/banking!)
			foreach ( var cpOp in n.CpScalarRemaps )
			{
				if ( cpOp.StartTime >= 0f && cpOp.EndTime > cpOp.StartTime && (age < cpOp.StartTime || age >= cpOp.EndTime) )
					continue;
				var cpVec = GetControlPointVector( cpOp.CpInput );
				var input = cpOp.CpField switch { 1 => cpVec.y, 2 => cpVec.z, _ => cpVec.x };
				var outMin = cpOp.OutputMin;
				var outMax = cpOp.OutputMax;
				if ( cpOp.OutputField is 7 or 16 )
				{
					outMin = Math.Clamp( outMin, 0f, 1f );
					outMax = Math.Clamp( outMax, 0f, 1f );
				}
				float val;
				if ( MathF.Abs( cpOp.InputMax - cpOp.InputMin ) < 1e-6f )
					val = input < cpOp.InputMax ? outMin : outMax;
				else
					val = MathX.Lerp( outMin, outMax, Math.Clamp( (input - cpOp.InputMin) / (cpOp.InputMax - cpOp.InputMin), 0f, 1f ) );

				switch ( cpOp.OutputField )
				{
					case 3:
						if ( cpOp.ScaleInitial ) val *= p.BaseRadius;
						p.Radius = cpOp.ScaleCurrent ? p.Radius * val : val;
						break;
					case 7:
						if ( cpOp.ScaleInitial ) val *= p.BaseAlpha;
						p.Alpha = cpOp.ScaleCurrent ? p.Alpha * val : val;
						break;
					case 10:
						if ( cpOp.ScaleInitial ) val *= p.BaseTrailLen;
						p.TrailLen = cpOp.ScaleCurrent ? p.TrailLen * val : val;
						break;
					case 16:
						p.AlphaAlt = cpOp.ScaleCurrent ? p.AlphaAlt * val : val;
						break;
				}
			}

			// Remap Control Point to Vector (Stage 1 type=109 — C_OP_RemapCPtoVector: color/position/velocity remaps!)
			foreach ( var cv in n.CpVectorRemaps )
			{
				if ( cv.StartTime >= 0f && cv.EndTime > cv.StartTime && (age < cv.StartTime || age >= cv.EndTime) )
					continue;
				ApplyCpVectorRemap( cv, ref p );
			}

			// Percentage Between Control Points (Stage 1 type=126 — beam/blade taper along CP start->end!)
			foreach ( var pb in n.PctBetweenCps )
			{
				if ( !TryGetControlPointLocal( pb.StartCp, out var sp ) || !TryGetControlPointLocal( pb.EndCp, out var ep ) )
					continue;
				var seg = ep - sp;
				var segLenSq = seg.LengthSquared;
				if ( segLenSq < 1e-5f ) continue;
				var pct = pb.RadialCheck
					? Math.Clamp( (p.Pos - sp).Length / MathF.Sqrt( segLenSq ), 0f, 1f )
					: Math.Clamp( Vector3.Dot( p.Pos - sp, seg ) / segLenSq, 0f, 1f );
				if ( pb.ActiveRange && (pct < MathF.Min( pb.InputMin, pb.InputMax ) || pct > MathF.Max( pb.InputMin, pb.InputMax )) )
					continue;
				var u = Math.Clamp( (pct - pb.InputMin) / (pb.InputMax - pb.InputMin), 0f, 1f );
				var val = MathX.Lerp( pb.OutputMin, pb.OutputMax, u );
				ApplyRemappedScalar( ref p, pb.OutputField, val, pb.ScaleInitial, pb.ScaleCurrent );
			}

			// Remap Distance to Camera (S1:116) & Distance to Control Point (S1:117)
			if ( n.DistRemaps.Count > 0 )
			{
				var cam = Scene?.Camera;
				foreach ( var dr in n.DistRemaps )
				{
					float dist;
					if ( dr.ToCamera )
					{
						if ( !cam.IsValid() ) continue;
						var worldPt = WorldTransform.PointToWorld( p.Pos * Scale );
						dist = worldPt.Distance( cam.WorldPosition );
					}
					else
					{
						TryGetControlPointLocal( dr.StartCp, out var cpPos );
						dist = (p.Pos - cpPos).Length * Scale;
					}
					if ( dr.ActiveRange && (dist < dr.DistMin || dist > dr.DistMax) )
						continue;
					var u = Math.Clamp( (dist - dr.DistMin) / MathF.Max( 1e-3f, dr.DistMax - dr.DistMin ), 0f, 1f );
					var v = MathX.Lerp( dr.OutputMin, dr.OutputMax, u );
					ApplyRemappedScalar( ref p, dr.OutputField, v, dr.ScaleInitial, dr.ScaleCurrent );
				}
			}

			// Lerp End Cap Scalar (Stage 1 type=39 — smooth fade-out after StopEmission!)
			if ( _stopped && n.EndCapLerps.Count > 0 )
			{
				foreach ( var ec in n.EndCapLerps )
				{
					var t = Math.Clamp( _stopElapsed / MathF.Max( 0.01f, ec.LerpTime ), 0f, 1f );
					switch ( ec.OutputField )
					{
						case 3: p.Radius = MathX.Lerp( p.Radius, ec.OutputValue, t ); break;
						case 7: p.Alpha = MathX.Lerp( p.Alpha, Math.Clamp( ec.OutputValue, 0f, 1f ), t ); break;
						case 16: p.AlphaAlt = MathX.Lerp( p.AlphaAlt, Math.Clamp( ec.OutputValue, 0f, 1f ), t ); break;
					}
				}
			}

			p.Alpha = Math.Clamp( p.Alpha * p.AlphaAlt, 0f, 1f );
			iIdx++;
		}
	}

	private void SpawnParticle( LayerRuntime rt )
	{
		var n = rt.Node;
		ref var p = ref rt.Pool[rt.Alive++];
		var id = rt.NextId++;
		p.Id = id;
		p.Birth = rt.SimTime;
		p.Pos = Vector3.Zero;
		p.Vel = Vector3.Zero;

		static float RandExp( float min, float max, float exp )
		{
			if ( max <= min ) return min;
			var u = Random.Shared.Float( 0f, 1f );
			if ( MathF.Abs( exp - 1f ) > 1e-3f ) u = MathF.Pow( u, exp );
			return MathX.Lerp( min, max, u );
		}

		p.Life = n.HasLifeRange
			? RandExp( n.LifeMin, n.LifeMax, n.LifeExp )
			: (n.SeqLifeFramerate > 0f && n.SpriteFrames > 1 ? Math.Clamp( n.SpriteFrames / n.SeqLifeFramerate, 0.05f, 30f ) : n.ConstantLifespan);
		p.BaseRadius = n.HasRadiusRange ? RandExp( n.RadiusMin, n.RadiusMax, n.RadiusExp ) : n.ConstantRadius;
		p.Radius = p.BaseRadius;
		p.BaseAlpha = (n.HasAlphaRange ? RandExp( n.AlphaMin, n.AlphaMax, n.AlphaExp ) : n.ConstantColor.a) * n.MaterialOpacity;
		if ( rt.IsWorldSmoke )
		{
			// Unlit world steam/fog cards with raw Alpha=1.0 (e.g. P_env_steam_bunker_256_lit_thick, env_ground_fog_256)
			// rely on Apex's lit spritecard lightmap attenuation; soften alpha so indoor rooms stay wispy instead of opaque white sheets.
			if ( p.BaseAlpha > 0.35f && n.RadiusMax >= 110f )
				p.BaseAlpha = MathF.Min( p.BaseAlpha * 0.22f, 0.24f );
			else if ( !n.IsAdditive && p.BaseAlpha > 0.25f )
				p.BaseAlpha *= 0.55f;
		}
		p.Alpha = p.BaseAlpha;
		p.AlphaAlt = 1f;

		var col = n.HasColorRange
			? Color.Lerp( n.ColorMin, n.ColorMax, Random.Shared.Float( 0f, 1f ) )
			: n.ConstantColor;
		var smokeLumaScale = (rt.IsWorldSmoke && !n.IsAdditive && (col.r + col.g + col.b) > 2.0f) ? 0.52f : 1f;
		p.BaseColor = new Color( col.r * n.MaterialTint.x * smokeLumaScale, col.g * n.MaterialTint.y * smokeLumaScale, col.b * n.MaterialTint.z * smokeLumaScale, 1f );
		p.Color = p.BaseColor;

		p.BaseRoll = n.HasRotationRange ? n.RotInitial + Random.Shared.Float( n.RotMin, n.RotMax ) : 0f;
		p.Roll = p.BaseRoll;
		p.RollSpeed = n.HasRotSpeedRange ? Random.Shared.Float( n.RotSpeedMin, n.RotSpeedMax ) : 0f;
		p.Yaw = n.HasYawRange ? n.YawInitial + Random.Shared.Float( n.YawMin, n.YawMax ) : 0f;
		p.BaseTrailLen = n.HasTrailLength ? Random.Shared.Float( n.TrailLenMin, n.TrailLenMax ) : 0.1f;
		p.TrailLen = p.BaseTrailLen;
		if ( n.SpriteFrames > 1 )
		{
			if ( n.HasSeqRange )
			{
				var lo = Math.Clamp( n.SeqMin, 0, n.SpriteFrames - 1 );
				var hi = Math.Clamp( n.SeqMax, lo, n.SpriteFrames - 1 );
				p.StartFrame = (byte)(hi > lo ? Random.Shared.Int( lo, hi ) : lo);
			}
			else
			{
				p.StartFrame = (byte)Random.Shared.Int( 0, n.SpriteFrames - 1 );
			}
		}
		else
		{
			p.StartFrame = 0;
		}

		// Remap Particle Count to Scalar (Stage 0 type=125 — tapering ropes, beams & portal ring endpoints)
		var burstSpan = n.EmitterKind == ApexVfxParser.EmitterKind.Instantaneous && n.EmitBurstMax > 0
			? n.EmitBurstMax
			: (n.PosRing && n.RingEvenCount > 0f ? (int)MathF.Round( n.RingEvenCount ) : Math.Max( 1, n.MaxParticles ));
		var localBurstIdx = Math.Clamp( rt.Alive - 1, 0, Math.Max( 0, burstSpan - 1 ) );
		foreach ( var cr in n.CountRemaps )
		{
			var lo = Math.Min( cr.InputMin, cr.InputMax );
			var hi = Math.Max( cr.InputMin, cr.InputMax );
			if ( hi <= lo ) continue;
			var span = hi - lo;
			var rawIdx = cr.FromEnd ? Math.Max( 0, burstSpan - 1 - localBurstIdx ) : localBurstIdx;
			if ( cr.ActiveRange && (rawIdx < lo || rawIdx > hi) ) continue;
			var t = Math.Clamp( (rawIdx - lo) / (float)span, 0f, 1f );
			var v = MathX.Lerp( cr.OutputMin, cr.OutputMax, t );
			switch ( cr.FieldOutput )
			{
				case 3:
					p.BaseRadius = MathF.Max( 0.02f, cr.ScaleInitial ? p.BaseRadius * v : v );
					p.Radius = p.BaseRadius;
					break;
				case 7:
					p.BaseAlpha = Math.Clamp( cr.ScaleInitial ? p.BaseAlpha * v : v, 0f, 1f );
					p.Alpha = p.BaseAlpha;
					break;
				case 16:
					p.AlphaAlt = Math.Clamp( cr.ScaleInitial ? p.AlphaAlt * v : v, 0f, 1f );
					break;
			}
		}

		// Initializer Remap Control Point to Vector (Stage 0 type=109)
		foreach ( var cv in n.InitCpVectorRemaps )
		{
			ApplyCpVectorRemap( cv, ref p, isInit: true );
		}

		// Position Along Path (Stage 0 type=82 random & type=83 sequential — beams, arcs & plasma saber!)
		if ( n.PosPath && TryGetControlPointLocal( n.PathEndCp, out _ ) )
		{
			float t;
			if ( n.PosPathRandom )
			{
				t = Random.Shared.Float( 0f, 1f );
			}
			else
			{
				var count = MathF.Max( 2f, n.PathCount );
				var nInt = Math.Max( 2, (int)MathF.Round( count ) );
				var idx = n.PathLoop ? (id % nInt) : Math.Min( id, nInt - 1 );
				t = idx / (float)(nInt - 1);
				if ( n.PathReversed ) t = 1f - t;
			}
			p.Pos += EvaluatePathPoint( n.PathStartCp, n.PathEndCp, n.PathBulgeControl, n.PathBulge, n.PathMidPoint, t, id );
		}

		// Position Within Sphere Random (Stage 0 type=95)
		if ( n.PosSphere )
		{
			var dir = Vector3.Random;
			if ( dir.LengthSquared < 1e-4f ) dir = Vector3.Up;
			dir = dir.Normal;
			var dist = Random.Shared.Float( n.SphereMin, n.SphereMax );
			p.Pos += new Vector3( dir.x * n.SphereBias.x, dir.y * n.SphereBias.y, dir.z * n.SphereBias.z ) * dist;
			var spd = Random.Shared.Float( n.SphereSpeedMin, n.SphereSpeedMax );
			p.Vel += dir * spd;
			p.Vel += new Vector3(
				Random.Shared.Float( n.SphereLocalVelMin.x, n.SphereLocalVelMax.x ),
				Random.Shared.Float( n.SphereLocalVelMin.y, n.SphereLocalVelMax.y ),
				Random.Shared.Float( n.SphereLocalVelMin.z, n.SphereLocalVelMax.z ) );
		}

		// Position Along Ring (Stage 0 type=84 — -1 is the unset angle sentinel; negative degrees like -90..270 are valid)
		if ( n.PosRing )
		{
			float angRad;
			var hasCustomAngle = n.RingAngleMin != -1f || n.RingAngleMax != -1f;
			var minDeg = n.RingAngleMin == -1f ? 0f : n.RingAngleMin;
			var maxDeg = n.RingAngleMax == -1f ? 360f : n.RingAngleMax;
			if ( n.RingEven )
			{
				var count = n.RingEvenCount > 0f ? n.RingEvenCount : Math.Max( 1, n.EmitBurstMax );
				var countInt = Math.Max( 1, (int)MathF.Round( count ) );
				var denom = MathF.Max( 1f, count - (hasCustomAngle ? 1f : 0f) );
				var t = (localBurstIdx % countInt) / denom;
				angRad = MathX.Lerp( minDeg, maxDeg, t ).DegreeToRadian();
			}
			else
			{
				var loDeg = MathF.Min( minDeg, maxDeg );
				var hiDeg = MathF.Max( minDeg, maxDeg );
				angRad = Random.Shared.Float( loDeg, hiDeg ).DegreeToRadian();
			}
			var r = n.RingRadius + Random.Shared.Float( -n.RingThickness, n.RingThickness );
			var local = new Vector3( MathF.Cos( angRad ) * r, MathF.Sin( angRad ) * r, 0f );
			var ringRot = new Angles( n.RingPitch, n.RingYaw, n.RingRoll ).ToRotation();
			var offset = ringRot * local;
			p.Pos += offset;
			var spd = Random.Shared.Float( n.RingSpeedMin, n.RingSpeedMax );
			if ( MathF.Abs( spd ) > 1e-4f && offset.LengthSquared > 1e-4f )
				p.Vel += offset.Normal * spd;
		}

		// Position Within Box Random (Stage 0 type=91)
		if ( n.PosBox )
		{
			p.Pos += new Vector3(
				Random.Shared.Float( n.BoxMin.x, n.BoxMax.x ),
				Random.Shared.Float( n.BoxMin.y, n.BoxMax.y ),
				Random.Shared.Float( n.BoxMin.z, n.BoxMax.z ) );
		}

		// Position Modify Offset Random (Stage 0 type=89)
		if ( n.PosOffset )
		{
			p.Pos += new Vector3(
				Random.Shared.Float( n.OffsetMin.x, n.OffsetMax.x ),
				Random.Shared.Float( n.OffsetMin.y, n.OffsetMax.y ),
				Random.Shared.Float( n.OffsetMin.z, n.OffsetMax.z ) );
		}

		// Velocity Random (Stage 0 type=190)
		if ( n.HasVelRandom )
		{
			if ( MathF.Abs( n.VelSpeedMin ) > 1e-4f || MathF.Abs( n.VelSpeedMax ) > 1e-4f )
				p.Vel += Vector3.Random.Normal * Random.Shared.Float( n.VelSpeedMin, n.VelSpeedMax );
			p.Vel += new Vector3(
				Random.Shared.Float( n.VelLocalMin.x, n.VelLocalMax.x ),
				Random.Shared.Float( n.VelLocalMin.y, n.VelLocalMax.y ),
				Random.Shared.Float( n.VelLocalMin.z, n.VelLocalMax.z ) );
		}

		// Velocity Noise (Stage 0 type=189 — wind-swept dust & sand sheets)
		if ( n.HasVelNoise )
		{
			var spd = Random.Shared.Float( n.VelNoiseMin, n.VelNoiseMax ) * 0.35f;
			p.Vel += new Vector3( spd, Random.Shared.Float( -18f, 18f ), Random.Shared.Float( -6f, 12f ) );
		}

		// When simulating in SpaceRoot or EmitInWorldSpace, non-locked trails/ropes/ribbons spawn at the current Anchor pose so
		// moving blades & Trident wingtips leave genuine curved trails, while locked or path-maintained beams stay glued!
		var isPathBound = n.PosPath || n.MaintainPath is not null;
		var isSwipeTrail = !isPathBound && (n.RenderKind is ApexVfxParser.RenderKind.Rope or ApexVfxParser.RenderKind.Ribbon || n.EmitterKind == ApexVfxParser.EmitterKind.Distance);
		if ( EmitInWorldSpace && Anchor.IsValid() && !n.LockToCp && !isPathBound )
		{
			var anchorTx = Anchor.WorldTransform;
			var invScale = Scale > 1e-4f ? 1f / Scale : 1f;
			p.Pos = anchorTx.Position * invScale + anchorTx.Rotation * p.Pos;
			p.Vel = anchorTx.Rotation * p.Vel;
		}
		else if ( SpaceRoot.IsValid() && Anchor.IsValid() && !n.LockToCp && isSwipeTrail )
		{
			var anchorLocal = GetAnchorInLocalSpace();
			var invScale = Scale > 1e-4f ? 1f / Scale : 1f;
			p.Pos = anchorLocal.Position * invScale + anchorLocal.Rotation * p.Pos;
			p.Vel = anchorLocal.Rotation * p.Vel;
		}
	}

	private static void ApplyRemappedScalar( ref Particle p, int field, float val, bool scaleInitial, bool scaleCurrent )
	{
		switch ( field )
		{
			case 3:
				if ( scaleInitial ) val *= p.BaseRadius;
				p.Radius = MathF.Max( 0.01f, scaleCurrent ? p.Radius * val : val );
				break;
			case 7:
				val = Math.Clamp( val, 0f, 1f );
				if ( scaleInitial ) val *= p.BaseAlpha;
				p.Alpha = Math.Clamp( scaleCurrent ? p.Alpha * val : val, 0f, 1f );
				break;
			case 10:
				if ( scaleInitial ) val *= p.BaseTrailLen;
				p.TrailLen = MathF.Max( 0.01f, scaleCurrent ? p.TrailLen * val : val );
				break;
			case 16:
				val = Math.Clamp( val, 0f, 1f );
				p.AlphaAlt = Math.Clamp( scaleCurrent ? p.AlphaAlt * val : val, 0f, 1f );
				break;
		}
	}

	private void ApplyCpVectorRemap( ApexVfxParser.RemapCpVectorOp cv, ref Particle p, bool isInit = false )
	{
		var cpVec = GetControlPointVector( cv.CpInput );
		var outMin = cv.OutputMin;
		var outMax = cv.OutputMax;
		if ( cv.LocalSpaceCp >= 0 && _resolvedCpRot.TryGetValue( cv.LocalSpaceCp, out var lrot ) )
		{
			outMin = lrot * outMin;
			outMax = lrot * outMax;
		}

		static float RemapAxis( float v, float iMin, float iMax, float oMin, float oMax )
		{
			if ( MathF.Abs( iMax - iMin ) < 1e-6f )
				return v < iMax ? oMin : oMax;
			return MathX.Lerp( oMin, oMax, Math.Clamp( (v - iMin) / (iMax - iMin), 0f, 1f ) );
		}

		var rx = RemapAxis( cpVec.x, cv.InputMin.x, cv.InputMax.x, outMin.x, outMax.x );
		var ry = RemapAxis( cpVec.y, cv.InputMin.y, cv.InputMax.y, outMin.y, outMax.y );
		var rz = RemapAxis( cpVec.z, cv.InputMin.z, cv.InputMax.z, outMin.z, outMax.z );

		if ( cv.OutputField == 6 ) // Color
		{
			if ( cv.ScaleInitial )
			{
				rx *= p.BaseColor.r;
				ry *= p.BaseColor.g;
				rz *= p.BaseColor.b;
			}
			if ( cv.ScaleCurrent )
			{
				rx *= p.Color.r;
				ry *= p.Color.g;
				rz *= p.Color.b;
			}
			var c = new Color( Math.Clamp( rx, 0f, 4f ), Math.Clamp( ry, 0f, 4f ), Math.Clamp( rz, 0f, 4f ), 1f );
			p.Color = c;
			if ( isInit ) p.BaseColor = c;
		}
		else if ( cv.OutputField == 0 ) // Position
		{
			var v = new Vector3( rx, ry, rz );
			p.Pos = cv.Offset ? p.Pos + v : v;
		}
		else if ( cv.OutputField == 2 ) // Velocity
		{
			var v = new Vector3( rx, ry, rz );
			p.Vel = cv.Offset ? p.Vel + v : v;
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;

		_age += Time.Delta;
		if ( MaxDuration > 0f && _age >= MaxDuration )
		{
			GameObject.Destroy();
			return;
		}
		if ( SpaceRoot is not null && !SpaceRoot.IsValid() )
		{
			GameObject.Destroy();
			return;
		}
		if ( Anchor is not null && !Anchor.IsValid() )
		{
			GameObject.Destroy();
			return;
		}
		SyncRootTransform();

		var cam = Scene?.Camera;
		if ( !cam.IsValid() ) return;

		if ( IsWorldMapEffect && _sleepingFar && Time.Now < _nextFarCheck )
			return;

		var camPos = cam.WorldPosition;
		var distSq = WorldPosition.DistanceSquared( camPos );
		var cullDist = _initialized ? _maxDrawDist : 14000f;
		if ( IsWorldMapEffect && distSq > cullDist * cullDist )
		{
			if ( !_sleepingFar )
			{
				_sleepingFar = true;
				SetRenderEnabled( false );
			}
			_nextFarCheck = Time.Now + 0.45f + (GetHashCode() & 31) * 0.015f;
			return;
		}

		if ( _sleepingFar )
		{
			_sleepingFar = false;
			SetRenderEnabled( true );
		}

		if ( !_initialized )
		{
			if ( IsWorldMapEffect )
			{
				if ( _lastWorldInitFrameTime != Time.Now )
				{
					_lastWorldInitFrameTime = Time.Now;
					_worldInitsThisFrame = 0;
				}
				if ( _worldInitsThisFrame >= MaxWorldVfxInitsPerFrame )
					return;
				_worldInitsThisFrame++;
			}
			Initialize();
		}

		if ( _layers.Count == 0 ) return;

		var dt = Math.Clamp( Time.Delta, 0f, 0.06f );
		StepAll( dt );

		// Auto-destroy non-looping/stopped effects once every layer has finished emitting and all particles expired.
		if ( !IsWorldMapEffect && !Loop && (_stopped || _age > 0.35f) )
		{
			var anyActive = false;
			foreach ( var layer in _layers )
			{
				if ( layer.Alive > 0 )
				{
					anyActive = true;
					break;
				}
				if ( !_stopped )
				{
					var n = layer.Node;
					var stillEmitting = layer.SimTime < n.EmitStartTime
						|| (n.EmitterKind is ApexVfxParser.EmitterKind.Continuous or ApexVfxParser.EmitterKind.Noise
							&& (n.EmitDuration <= 0f || layer.SimTime <= n.EmitStartTime + n.EmitDuration))
						|| (n.EmitterKind is ApexVfxParser.EmitterKind.Instantaneous or ApexVfxParser.EmitterKind.None && !layer.BurstFired);
					if ( stillEmitting )
					{
						anyActive = true;
						break;
					}
				}
			}
			if ( !anyActive )
			{
				GameObject.Destroy();
				return;
			}
		}

		if ( !IsWorldMapEffect )
		{
			// First-person & attached effects rebuild GPU quads in OnPreRender / SyncToFinalPose AFTER Camera + ViewModel finalize!
			return;
		}

		SyncRenderGeometry();
	}

	protected override void OnPreRender()
	{
		if ( Application.IsDedicatedServer || !_initialized || _sleepingFar || _layers.Count == 0 )
			return;
		if ( !IsWorldMapEffect )
			SyncRenderGeometry();
	}

	/// <summary>
	/// Re-synchronizes root/attachment transforms and rebuilds GPU billboard quads using the final camera &amp; viewmodel
	/// bone pose for this exact frame (eliminates 1-frame camera/movement lag on weapon &amp; heirloom effects!).
	/// </summary>
	internal void SyncRenderGeometry()
	{
		if ( Application.IsDedicatedServer || !_initialized || _sleepingFar || _layers.Count == 0 )
			return;
		var cam = Scene?.Camera;
		if ( !cam.IsValid() ) return;
		if ( (SpaceRoot is not null && !SpaceRoot.IsValid()) || (Anchor is not null && !Anchor.IsValid()) )
			return;

		SyncRootTransform();
		UpdateResolvedControlPoints();
		var camPos = cam.WorldPosition;

		// Build world-space dynamic GPU vertices & update 3D models / lights
		var wt = WorldTransform;
		var invRot = wt.Rotation.Inverse;
		var camLocal = invRot * (camPos - wt.Position);
		var camFwdLocal = (invRot * cam.WorldRotation.Forward).Normal;
		var camRightLocal = (invRot * cam.WorldRotation.Right).Normal;
		var camUpLocal = (invRot * cam.WorldRotation.Up).Normal;
		var hasSpaceRoot = (SpaceRoot.IsValid() || EmitInWorldSpace) && Anchor.IsValid();
		var anchorLocal = hasSpaceRoot ? GetAnchorInLocalSpace() : global::Transform.Zero;
		var anyQuads = false;

		var baseCpResolved = true;
		foreach ( var layer in _layers )
		{
			var n = layer.Node;
			if ( n.SetCpPositions.Count > 0 )
			{
				UpdateResolvedControlPoints( n.SetCpPositions );
				baseCpResolved = false;
			}
			else if ( !baseCpResolved )
			{
				UpdateResolvedControlPoints();
				baseCpResolved = true;
			}
			var isPathBound = n.PosPath || n.MaintainPath is not null;
			var isSwipeTrail = !isPathBound && (n.RenderKind is ApexVfxParser.RenderKind.Rope or ApexVfxParser.RenderKind.Ribbon || n.EmitterKind == ApexVfxParser.EmitterKind.Distance);
			var lockToAnchor = hasSpaceRoot && !isPathBound && (n.LockToCp || n.Models.Count > 0 || (FirstPerson && !isSwipeTrail));
			// 1. 3D Models (Stage 2 type=135)
			if ( layer.ModelInstances.Count > 0 )
			{
				if ( layer.Alive > 0 )
				{
					ref var p = ref layer.Pool[0];
					var tint = new Color(
						p.Color.r * ColorTint.r,
						p.Color.g * ColorTint.g,
						p.Color.b * ColorTint.b,
						Math.Clamp( p.Alpha * ColorTint.a, 0f, 1f ) );
					foreach ( var (mgo, mr, def) in layer.ModelInstances )
					{
						if ( !mgo.IsValid() || !mr.IsValid() ) continue;
						var maxScale = mr.Model is { } mdl && mdl.Bounds.Size.Length < 4f ? 300f : 50f;
						var s = Math.Clamp( p.Radius * Scale, 0.001f, maxScale );
						mr.Enabled = p.Alpha > 0.005f;
						var basePos = p.Pos * Scale;
						var baseRot = (new Angles( 0f, p.Yaw, p.Roll ) + def.LocalAngles).ToRotation();
						if ( lockToAnchor )
						{
							mgo.LocalPosition = anchorLocal.Position + anchorLocal.Rotation * basePos;
							mgo.LocalRotation = anchorLocal.Rotation * baseRot;
						}
						else
						{
							mgo.LocalPosition = basePos;
							if ( MathF.Abs( p.Yaw ) > 1e-3f || MathF.Abs( p.Roll ) > 1e-3f )
								mgo.LocalRotation = baseRot;
						}
						mgo.LocalScale = new Vector3( s );
						mr.Tint = tint;
					}
				}
				else
				{
					foreach ( var (_, mr, _) in layer.ModelInstances )
						if ( mr.IsValid() ) mr.Enabled = false;
				}
			}

			// 2. Dynamic Light (Stage 2 type=134)
			if ( layer.Light.IsValid() )
			{
				if ( layer.Alive > 0 )
				{
					ref var p = ref layer.Pool[0];
					layer.Light.Enabled = p.Alpha > 0.01f;
					layer.Light.LocalPosition = p.Pos * Scale;
					layer.Light.Radius = Math.Clamp( p.Radius * Scale * n.LightRadiusScale * 6f, 64f, 1200f );
					layer.Light.LightColor = p.Color * Math.Clamp( n.LightIntensity * p.Alpha * 1.1f, 0f, 4f );
				}
				else
				{
					layer.Light.Enabled = false;
				}
			}

			// 3. Per-Frame Dynamic GPU Batch (Sprites / Trails / Ropes streamed via SceneCustomObject)
			if ( layer.Material is null || layer.Verts is null )
				continue;

			var quadCount = 0;
			var u0 = n.FlipU ? 1f : 0f;
			var u1 = n.FlipU ? 0f : 1f;
			var v0 = n.FlipV ? 1f : 0f;
			var v1 = n.FlipV ? 0f : 1f;

			var minRadius = FirstPerson ? 0.02f : 0.2f;
			if ( n.RenderKind == ApexVfxParser.RenderKind.Ribbon && layer.Alive >= 2 )
			{
				// C_OP_RenderRibbon (S2:139 — blade swipe ribbons & trails spanning RibbonCpStart -> RibbonCpEnd)
				TryGetControlPointLocal( n.RibbonCpStart, out var rStart );
				TryGetControlPointLocal( n.RibbonCpEnd, out var rEnd );
				var bladeVec = (rEnd - rStart) * Scale;
				var useBladeSpan = bladeVec.LengthSquared > 0.25f;
				var scrollV = layer.SimTime * n.RopeScrollRate + n.RopeTexOffset;
				var texelScale = n.RopeTexelSize > 1e-6f ? Math.Clamp( n.RopeTexelSize, 1e-5f, 16f ) : 0.01f;
				var arcV = 0f;
				var segs = layer.Alive - 1;
				for ( var sIdx = 0; sIdx < segs && quadCount < layer.MaxQuads; sIdx++ )
				{
					ref var a = ref layer.Pool[sIdx];
					ref var b = ref layer.Pool[sIdx + 1];
					var pa = lockToAnchor ? anchorLocal.Position + anchorLocal.Rotation * (a.Pos * Scale) : a.Pos * Scale;
					var pb = lockToAnchor ? anchorLocal.Position + anchorLocal.Rotation * (b.Pos * Scale) : b.Pos * Scale;
					var seg = pb - pa;
					var segLen = seg.Length;
					if ( segLen < 1e-3f ) continue;
					var mid = (pa + pb) * 0.5f;
					var toCam = (camLocal - mid).Normal;
					Vector3 wa, wb, norm;
					if ( useBladeSpan )
					{
						wa = bladeVec * 0.5f;
						wb = bladeVec * 0.5f;
						var nrm = Vector3.Cross( seg / segLen, bladeVec.Normal );
						norm = nrm.LengthSquared > 1e-4f ? nrm.Normal : toCam;
					}
					else
					{
						var side = Vector3.Cross( seg / segLen, toCam );
						side = side.LengthSquared < 1e-4f ? camRightLocal : side.Normal;
						wa = side * Math.Clamp( a.Radius * Scale * 0.5f, minRadius, 512f );
						wb = side * Math.Clamp( b.Radius * Scale * 0.5f, minRadius, 512f );
						norm = toCam;
					}
					var ca = (Color32)a.Color.WithAlpha( a.Alpha );
					var cb = (Color32)b.Color.WithAlpha( b.Alpha );
					var va = (n.RopeScaleByParticleDist ? arcV * texelScale : sIdx / (float)segs) + scrollV;
					arcV += segLen;
					var vb = (n.RopeScaleByParticleDist ? arcV * texelScale : (sIdx + 1) / (float)segs) + scrollV;
					var tanDir = wa.LengthSquared > 1e-5f ? wa.Normal : camRightLocal;
					WriteQuad( layer.Verts, quadCount++, wt, pa - wa, pa + wa, pb + wb, pb - wb, norm, tanDir,
						new Vector2( u0, va ), new Vector2( u1, va ), new Vector2( u1, vb ), new Vector2( u0, vb ), ca, cb );
				}
			}
			else if ( n.RenderKind == ApexVfxParser.RenderKind.Rope && !isPathBound && _controlPoints.Count > 0 && Anchor.IsValid() )
			{
				// Multi-control-point rope/chain without PosPath/MaintainPath (e.g. Ash nunchuck chain lightning, Rampart wrench arcs).
				var cpPts = new List<Vector3>( _controlPoints.Count + 1 ) { hasSpaceRoot ? anchorLocal.Position : Vector3.Zero };
				foreach ( var kv in _controlPoints.OrderBy( k => k.Key ) )
				{
					if ( kv.Value.IsValid() )
						cpPts.Add( GameObject.WorldTransform.PointToLocal( kv.Value.WorldPosition ) );
				}
				if ( cpPts.Count >= 2 )
				{
					var baseRadius = layer.Alive > 0 ? layer.Pool[0].Radius : n.ConstantRadius;
					var baseCol = layer.Alive > 0 ? layer.Pool[0].Color : n.ConstantColor;
					var baseAlpha = layer.Alive > 0 ? layer.Pool[0].Alpha : Math.Clamp( n.ConstantColor.a * n.MaterialOpacity, 0.2f, 1f );
					if ( baseAlpha > 0.004f )
					{
						var subPerSpan = Math.Clamp( (layer.MaxQuads - 1) / Math.Max( 1, cpPts.Count - 1 ), 1, 6 );
						var totalSegs = (cpPts.Count - 1) * subPerSpan;
						var scrollU = layer.SimTime * (MathF.Abs( n.RopeScrollRate ) > 1e-3f ? n.RopeScrollRate : 2.5f) + n.RopeTexOffset;
						var wHalf = Math.Clamp( baseRadius * Scale * 0.5f, minRadius, 512f );
						var col32 = (Color32)baseCol.WithAlpha( baseAlpha );
						var prevPt = cpPts[0];
						var segIndex = 0;
						for ( var c = 0; c < cpPts.Count - 1 && quadCount < layer.MaxQuads; c++ )
						{
							var startPt = cpPts[c];
							var endPt = cpPts[c + 1];
							var spanLen = startPt.Distance( endPt );
							var jitterAmp = Math.Clamp( spanLen * 0.06f, 0.02f, 1.4f );
							for ( var sub = 1; sub <= subPerSpan && quadCount < layer.MaxQuads; sub++ )
							{
								var frac = sub / (float)subPerSpan;
								var nextPt = Vector3.Lerp( startPt, endPt, frac );
								if ( sub < subPerSpan )
								{
									var seed = layer.SimTime * 28f + c * 11.3f + sub * 5.7f;
									nextPt += new Vector3(
										MathF.Sin( seed ) * jitterAmp,
										MathF.Cos( seed * 1.37f ) * jitterAmp,
										MathF.Sin( seed * 0.83f + 1.2f ) * jitterAmp );
								}
								var seg = nextPt - prevPt;
								if ( seg.LengthSquared >= 1e-5f )
								{
									var mid = (prevPt + nextPt) * 0.5f;
									var toCam = (camLocal - mid).Normal;
									var side = Vector3.Cross( seg.Normal, toCam );
									side = side.LengthSquared < 1e-4f ? camRightLocal : side.Normal;
									var wa = side * wHalf;
									var va = segIndex / (float)totalSegs + scrollU;
									var vb = (segIndex + 1) / (float)totalSegs + scrollU;
									WriteQuad( layer.Verts, quadCount++, wt, prevPt - wa, prevPt + wa, nextPt + wa, nextPt - wa, toCam, side,
										new Vector2( u0, va ), new Vector2( u1, va ), new Vector2( u1, vb ), new Vector2( u0, vb ), col32, col32 );
								}
								prevPt = nextPt;
								segIndex++;
							}
						}
					}
				}
			}
			else if ( n.RenderKind == ApexVfxParser.RenderKind.Rope && layer.Alive >= 2 )
			{
				// Rope rendering with Catmull-Rom subdivision, world-unit V arc-length UVs, and MaintainPath re-sync
				if ( n.MaintainPath is { } mp && (mp.CohesionStrength >= 0.99f || FirstPerson) && TryGetControlPointLocal( mp.EndCp, out _ ) )
				{
					var cnt = mp.UseParticleCount ? MathF.Max( 2f, layer.Alive ) : MathF.Max( 2f, mp.NumToAssign );
					var cntInt = Math.Max( 2, (int)MathF.Round( cnt ) );
					for ( var pi = 0; pi < layer.Alive; pi++ )
					{
						var idx = mp.Loop ? (pi % cntInt) : Math.Min( pi, cntInt - 1 );
						var tPath = idx / (float)(cntInt - 1);
						layer.Pool[pi].Pos = EvaluatePathPoint( mp.StartCp, mp.EndCp, mp.BulgeControl, mp.Bulge, mp.MidPoint, tPath, layer.Pool[pi].Id );
					}
				}

				var closed = n.PosRing && n.CountRemaps.Count == 0 && (n.RingAngleMin == -1f && n.RingAngleMax == -1f);
				var segs = closed ? layer.Alive : layer.Alive - 1;
				var subdiv = Math.Clamp( n.RopeSubdivCount, 1, 6 );
				if ( segs * subdiv > layer.MaxQuads )
					subdiv = Math.Max( 1, layer.MaxQuads / Math.Max( 1, segs ) );
				var scrollV = layer.SimTime * n.RopeScrollRate + n.RopeTexOffset;
				var texelScale = n.RopeTexelSize > 1e-6f ? Math.Clamp( n.RopeTexelSize, 1e-5f, 16f ) : 0.01f;
				var arcDist = 0f;

				Vector3 GetRopePos( int idx )
				{
					var ci = closed ? ((idx % layer.Alive) + layer.Alive) % layer.Alive : Math.Clamp( idx, 0, layer.Alive - 1 );
					var raw = layer.Pool[ci].Pos * Scale;
					return lockToAnchor ? anchorLocal.Position + anchorLocal.Rotation * raw : raw;
				}

				// Build watertight Catmull-Rom polyline points first so adjacent segments share mitered side vectors (zero curve cracks)
				var maxPts = Math.Min( segs * subdiv + 1, layer.MaxQuads + 1 );
				if ( layer.RopePts is null || layer.RopePts.Length < maxPts )
				{
					layer.RopePts = new Vector3[maxPts];
					layer.RopeSides = new Vector3[maxPts];
					layer.RopeNorms = new Vector3[maxPts];
					layer.RopeRads = new float[maxPts];
					layer.RopeV = new float[maxPts];
					layer.RopeCols = new Color32[maxPts];
					layer.RopeVis = new bool[maxPts];
				}
				var pts = layer.RopePts;
				var rads = layer.RopeRads;
				var cols = layer.RopeCols;
				var vCoords = layer.RopeV;
				var vis = layer.RopeVis;
				var ptCount = 0;

				void AddPt( Vector3 pos, float rad, Color col, float alpha )
				{
					if ( ptCount >= maxPts ) return;
					if ( ptCount > 0 )
						arcDist += pos.Distance( pts[ptCount - 1] );
					pts[ptCount] = pos;
					rads[ptCount] = Math.Clamp( rad * Scale * 0.5f, minRadius, 512f );
					cols[ptCount] = (Color32)col.WithAlpha( alpha );
					vCoords[ptCount] = arcDist * texelScale + scrollV;
					vis[ptCount] = alpha > 0.004f;
					ptCount++;
				}

				for ( var sIdx = 0; sIdx < segs && ptCount < maxPts; sIdx++ )
				{
					var iA = sIdx;
					var iB = (sIdx + 1) % layer.Alive;
					ref var a = ref layer.Pool[iA];
					ref var b = ref layer.Pool[iB];
					var p0 = GetRopePos( sIdx - 1 );
					var p1 = GetRopePos( sIdx );
					var p2 = GetRopePos( sIdx + 1 );
					var p3 = GetRopePos( sIdx + 2 );

					if ( sIdx == 0 )
						AddPt( p1, a.Radius, a.Color, a.Alpha );

					for ( var sub = 1; sub <= subdiv && ptCount < maxPts; sub++ )
					{
						var f = sub / (float)subdiv;
						Vector3 curPos;
						if ( subdiv == 1 )
						{
							curPos = p2;
						}
						else
						{
							var f2 = f * f;
							var f3 = f2 * f;
							curPos = 0.5f * ((2f * p1)
								+ (-p0 + p2) * f
								+ (2f * p0 - 5f * p1 + 4f * p2 - p3) * f2
								+ (-p0 + 3f * p1 - 3f * p2 + p3) * f3);
						}
						AddPt( curPos, MathX.Lerp( a.Radius, b.Radius, f ), Color.Lerp( a.Color, b.Color, f ), MathX.Lerp( a.Alpha, b.Alpha, f ) );
					}
				}

				if ( ptCount >= 2 )
				{
					var sides = layer.RopeSides;
					var norms = layer.RopeNorms;
					for ( var k = 0; k < ptCount; k++ )
					{
						Vector3 tang;
						if ( k == 0 ) tang = pts[1] - pts[0];
						else if ( k == ptCount - 1 ) tang = pts[k] - pts[k - 1];
						else tang = pts[k + 1] - pts[k - 1];
						var toCam = (camLocal - pts[k]).Normal;
						var s = tang.LengthSquared > 1e-6f ? Vector3.Cross( tang.Normal, toCam ) : camRightLocal;
						sides[k] = s.LengthSquared < 1e-4f ? camRightLocal : s.Normal;
						norms[k] = toCam;
					}

					for ( var k = 0; k < ptCount - 1 && quadCount < layer.MaxQuads; k++ )
					{
						if ( !vis[k] && !vis[k + 1] ) continue;
						var wa = sides[k] * rads[k];
						var wb = sides[k + 1] * rads[k + 1];
						WriteQuad( layer.Verts, quadCount++, wt,
							pts[k] - wa, pts[k] + wa, pts[k + 1] + wb, pts[k + 1] - wb,
							norms[k], sides[k],
							new Vector2( u0, vCoords[k] ), new Vector2( u1, vCoords[k] ),
							new Vector2( u1, vCoords[k + 1] ), new Vector2( u0, vCoords[k + 1] ),
							cols[k], cols[k + 1] );
					}
				}
			}
			else
			{
				for ( var pi = 0; pi < layer.Alive && quadCount < layer.MaxQuads; pi++ )
				{
					ref var p = ref layer.Pool[pi];
					if ( p.Alpha <= 0.004f || p.Radius <= 0.005f ) continue;

					var pos = lockToAnchor ? anchorLocal.Position + anchorLocal.Rotation * (p.Pos * Scale) : p.Pos * Scale;
					var r = Math.Clamp( p.Radius * Scale, minRadius, 2048f );
					var col = (Color32)p.Color.WithAlpha( p.Alpha );

					Vector3 rx, ry, norm;
					if ( n.RenderKind == ApexVfxParser.RenderKind.Trail )
					{
						// 1:1 C_OP_RenderSpritesTrail (RenderSpriteTrailArray + RenderSpriteCardArray_0):
						// Anchor head at pos; extend tail along +vel when TrailReverseVel (thruster jets!) else -vel (sparks).
						var vel = lockToAnchor ? anchorLocal.Rotation * p.Vel : p.Vel;
						var pAge = MathF.Max( 0f, layer.SimTime - p.Birth );
						var fadeFrac = n.TrailLengthFadeInTime > 1e-4f && pAge < n.TrailLengthFadeInTime
							? pAge / n.TrailLengthFadeInTime
							: 1f;
						var velLen = vel.Length;
						var dir = velLen > 1e-4f ? vel / velLen : (lockToAnchor ? anchorLocal.Rotation.Forward : Vector3.Forward);
						var rawLen = (n.TrailDecoupleVel ? fadeFrac : fadeFrac * velLen) * p.TrailLen * Scale;
						var len = Math.Clamp( rawLen, n.TrailMinLength * Scale, n.TrailMaxLength * Scale );
						if ( len < 0.05f ) continue;
						if ( n.TrailConstrainRadius && r > len * 0.5f )
							r = MathF.Max( minRadius, len * 0.5f );

						// Extend from head (pos) to tail (pos + trailDir * len) so p0/p1=head (V=qv1) and p2/p3=tail (V=qv0), matching RenderSpriteTrailArray 1:1!
						var trailDir = n.TrailReverseVel ? dir : -dir;
						var tailVec = trailDir * len;
						pos += tailVec * 0.5f;
						ry = tailVec * 0.5f;
						var toCam = (camLocal - pos).Normal;
						var side = Vector3.Cross( trailDir, toCam );
						rx = (side.LengthSquared > 1e-4f ? side.Normal : camRightLocal) * r;
						norm = toCam;
					}
					else if ( n.SpriteOrientationType == 2 )
					{
						// World-aligned flat card (e.g. ground rings / portal rings)
						var (sn, cs) = MathF.SinCos( p.Roll.DegreeToRadian() );
						rx = (Vector3.Forward * cs + Vector3.Left * sn) * r;
						ry = (Vector3.Left * cs - Vector3.Forward * sn) * r;
						norm = Vector3.Up;
					}
					else
					{
						var (sn, cs) = MathF.SinCos( p.Roll.DegreeToRadian() );
						rx = (camRightLocal * cs + camUpLocal * sn) * r;
						ry = (camUpLocal * cs - camRightLocal * sn) * r;
						norm = -camFwdLocal;
					}

					var tan = rx.LengthSquared > 1e-5f ? rx.Normal : Vector3.Right;
					float qu0 = u0, qu1 = u1, qv0 = v0, qv1 = v1;
					float qu0b = u0, qu1b = u1, qv0b = v0, qv1b = v1;
					float frameFrac = 0f;
					if ( n.SpriteFrames > 1 && n.SpriteCols > 0 && n.SpriteRows > 0 )
					{
						var pAge = MathF.Max( 0f, layer.SimTime - p.Birth );
						float exactFrame;
						bool wraps;
						if ( n.AnimUseFps && n.AnimRate > 0f )
						{
							exactFrame = p.StartFrame + pAge * n.AnimRate;
							wraps = true;
						}
						else if ( n.AnimFitLifetime && p.Life > 1e-4f )
						{
							var cycles = n.AnimRate > 0.01f ? n.AnimRate : 1f;
							exactFrame = (pAge / p.Life) * cycles * n.SpriteFrames;
							wraps = cycles > 1.01f;
						}
						else if ( n.AnimRate > 0.01f )
						{
							// When AnimUseFps is false, Source/Apex AnimRate is cycles per second (so AnimRate * SpriteFrames = FPS).
							exactFrame = p.StartFrame + pAge * n.AnimRate * n.SpriteFrames;
							wraps = true;
						}
						else if ( n.RenderKind == ApexVfxParser.RenderKind.Trail && p.Life > 1e-4f )
						{
							exactFrame = (pAge / p.Life) * n.SpriteFrames;
							wraps = false;
						}
						else
						{
							exactFrame = p.StartFrame % n.SpriteFrames;
							wraps = false;
						}

						var f0 = (int)MathF.Floor( exactFrame );
						frameFrac = exactFrame - f0;
						int frame, nextFrame;
						if ( wraps )
						{
							frame = ((f0 % n.SpriteFrames) + n.SpriteFrames) % n.SpriteFrames;
							nextFrame = (frame + 1) % n.SpriteFrames;
						}
						else
						{
							frame = Math.Clamp( f0, 0, n.SpriteFrames - 1 );
							nextFrame = Math.Clamp( f0 + 1, 0, n.SpriteFrames - 1 );
							if ( nextFrame == frame ) frameFrac = 0f;
						}

						var cellW = 1f / n.SpriteCols;
						var cellH = 1f / n.SpriteRows;
						var padU = n.SpriteTexture is { Width: > 0 } stw ? 0.5f / stw.Width : 0f;
						var padV = n.SpriteTexture is { Height: > 0 } sth ? 0.5f / sth.Height : 0f;

						var cx = frame % n.SpriteCols;
						var cy = frame / n.SpriteCols;
						var cu0 = cx * cellW + padU;
						var cu1 = (cx + 1) * cellW - padU;
						var cv0 = cy * cellH + padV;
						var cv1 = (cy + 1) * cellH - padV;
						qu0 = n.FlipU ? cu1 : cu0;
						qu1 = n.FlipU ? cu0 : cu1;
						qv0 = n.FlipV ? cv1 : cv0;
						qv1 = n.FlipV ? cv0 : cv1;

						var ncx = nextFrame % n.SpriteCols;
						var ncy = nextFrame / n.SpriteCols;
						var ncu0 = ncx * cellW + padU;
						var ncu1 = (ncx + 1) * cellW - padU;
						var ncv0 = ncy * cellH + padV;
						var ncv1 = (ncy + 1) * cellH - padV;
						qu0b = n.FlipU ? ncu1 : ncu0;
						qu1b = n.FlipU ? ncu0 : ncu1;
						qv0b = n.FlipV ? ncv1 : ncv0;
						qv1b = n.FlipV ? ncv0 : ncv1;
					}
					var bucketShift = MathF.Round( Math.Clamp( frameFrac, 0f, 1f ) * 63f ) * 2f;
					WriteQuad( layer.Verts, quadCount++, wt,
						pos - rx - ry, pos + rx - ry, pos + rx + ry, pos - rx + ry,
						norm, tan,
						new Vector2( qu0, qv1 ), new Vector2( qu1, qv1 ), new Vector2( qu1, qv0 ), new Vector2( qu0, qv0 ),
						col, col,
						new Vector2( qu0b + bucketShift, qv1b ), new Vector2( qu1b + bucketShift, qv1b ),
						new Vector2( qu1b + bucketShift, qv0b ), new Vector2( qu0b + bucketShift, qv0b ) );
				}
			}

			layer.QuadCount = quadCount;
			if ( quadCount > 0 ) anyQuads = true;
		}

		if ( _sceneObject.IsValid() )
		{
			_sceneObject.RenderingEnabled = anyQuads;
			if ( anyQuads )
			{
				var boundsCenter = EmitInWorldSpace && Anchor.IsValid() ? Anchor.WorldPosition : wt.Position;
				var ext = EmitInWorldSpace ? MathF.Max( _boundsExt, 1800f ) : _boundsExt;
				_sceneObject.Bounds = new BBox( boundsCenter - new Vector3( ext ), boundsCenter + new Vector3( ext ) );
			}
		}
	}

	private void RenderParticles( SceneObject so )
	{
		foreach ( var layer in _layers )
		{
			if ( layer.QuadCount <= 0 || layer.Material is null || layer.Verts is null )
				continue;
			Graphics.Draw(
				layer.Verts.AsSpan( 0, layer.QuadCount * 4 ),
				layer.QuadCount * 4,
				layer.Indices.AsSpan( 0, layer.QuadCount * 6 ),
				layer.QuadCount * 6,
				layer.Material,
				so.Attributes );
		}
	}

	private static void WriteQuad(
		Vertex[] verts, int quadIdx, in global::Transform wt,
		Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
		Vector3 normal, Vector3 tangent,
		Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3,
		Color32 c0, Color32 c1,
		Vector2 uv0b = default, Vector2 uv1b = default, Vector2 uv2b = default, Vector2 uv3b = default )
	{
		var b = quadIdx * 4;
		var wn = (wt.Rotation * normal).Normal;
		var wtDir = (wt.Rotation * tangent).Normal;
		var tan4 = new Vector4( wtDir.x, wtDir.y, wtDir.z, 1f );
		verts[b] = new Vertex { Position = wt.PointToWorld( p0 ), Normal = wn, Tangent = tan4, TexCoord0 = new Vector4( uv0.x, uv0.y, 0f, 0f ), TexCoord1 = new Vector4( uv0b.x, uv0b.y, 0f, 0f ), Color = c0 };
		verts[b + 1] = new Vertex { Position = wt.PointToWorld( p1 ), Normal = wn, Tangent = tan4, TexCoord0 = new Vector4( uv1.x, uv1.y, 0f, 0f ), TexCoord1 = new Vector4( uv1b.x, uv1b.y, 0f, 0f ), Color = c0 };
		verts[b + 2] = new Vertex { Position = wt.PointToWorld( p2 ), Normal = wn, Tangent = tan4, TexCoord0 = new Vector4( uv2.x, uv2.y, 0f, 0f ), TexCoord1 = new Vector4( uv2b.x, uv2b.y, 0f, 0f ), Color = c1 };
		verts[b + 3] = new Vertex { Position = wt.PointToWorld( p3 ), Normal = wn, Tangent = tan4, TexCoord0 = new Vector4( uv3.x, uv3.y, 0f, 0f ), TexCoord1 = new Vector4( uv3b.x, uv3b.y, 0f, 0f ), Color = c1 };
	}

	private void SetRenderEnabled( bool enabled )
	{
		if ( _sceneObject.IsValid() )
			_sceneObject.RenderingEnabled = enabled;
		foreach ( var layer in _layers )
		{
			if ( layer.Light.IsValid() ) layer.Light.Enabled = enabled;
			foreach ( var (_, mr, _) in layer.ModelInstances )
				if ( mr.IsValid() ) mr.Enabled = enabled;
		}
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !_sleepingFar ) SetRenderEnabled( true );
	}

	protected override void OnDisabled()
	{
		SetRenderEnabled( false );
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		_sceneObject?.Delete();
		_sceneObject = null;
		base.OnDestroy();
	}
}

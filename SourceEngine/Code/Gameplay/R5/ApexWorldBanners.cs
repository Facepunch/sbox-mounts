using System;
using System.Collections.Concurrent;

namespace Source1.R5;

internal readonly record struct ApexWorldBannerPlacement(
	string ModelPath,
	Transform Transform,
	ApexRuiMeshData RuiMesh );

internal static class ApexWorldBannerRegistry
{
	private static readonly ConcurrentDictionary<string, List<ApexWorldBannerPlacement>> _maps = new( StringComparer.OrdinalIgnoreCase );

	public static void Set( string mapName, List<ApexWorldBannerPlacement> entries )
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

	public static bool TryGet( string mapName, out List<ApexWorldBannerPlacement> entries )
	{
		if ( !string.IsNullOrEmpty( mapName ) && _maps.TryGetValue( mapName, out entries ) )
			return true;
		entries = null;
		return false;
	}
}

/// <summary>
/// Drives all in-world hanging Apex Arena banners (<c>survival_modular_flexscreens_01..05</c>, <c>apex_screen_05</c>,
/// <c>beacon_small_screen_02_off</c>, <c>path_tt_screen_01_off</c>) with s&amp;box-themed live displays.
/// Batches every banner's exact embedded <c>mstudioruimesh_t</c> front &amp; back quads into 4 shared world meshes
/// (Left, Center, Right, Horizontal TV) displaying official s&amp;box &amp; Facepunch logos, connected s&amp;box players
/// (real Steam avatars, display names, ping, active Legend &amp; weapon), and live session telemetry (players, FPS,
/// spawned props, uptime) cycling smoothly in sync across the entire map.
/// </summary>
[Title( "Apex World Banner System" ), Category( "Source 1" )]
public sealed class ApexWorldBannerSystem : Component
{
	private enum BannerSlot { Left = 0, Center = 1, Right = 2, HorizontalTv = 3 }
	private enum DisplayMode { SboxBrand = 0, LivePlayers = 1, LiveTelemetry = 2 }

	private readonly record struct PlayerCardInfo(
		string Name,
		ulong SteamId,
		int PingMs,
		bool IsHost,
		ApexLegendId Legend,
		string WeaponName );

	private readonly record struct SessionSnapshot(
		int PlayerCount,
		int PropCount,
		int NpcCount,
		int Fps,
		string UptimeText,
		string LocalWeapon,
		ApexLegendId LocalLegend,
		PlayerCardInfo[] Players );

	private const float ModeDuration = 11f;
	private const float TransitionDuration = 0.70f;
	private const float SurfaceBias = 1.45f;

	[Property] public string MapName { get; set; }

	private readonly SceneModel[] _slotModels = new SceneModel[4];
	private readonly Model[] _builtModels = new Model[4];
	private readonly Texture[] _slotTargets = new Texture[4];
	private readonly Material[] _slotMaterials = new Material[4];
	private readonly bool[] _slotUsed = new bool[4];
	private readonly Dictionary<ulong, Texture> _avatarCache = new();

	private Texture _sboxLogoTex;
	private Texture _facepunchLogoTex;
	private Texture _bannerBgTex;
	private Texture _apexLogoTex;
	private string _prettyMapName;
	private bool _initialized;

	private float _cycleTime;
	private float _sessionTime;
	private float _smoothedFps = 60f;
	private DisplayMode _lastRenderedMode = (DisplayMode)(-1);
	private ApexLegendId _lastLocalLegend = (ApexLegendId)(-1);
	private TimeSince _sinceDraw;
	private int _bannerCount;

	public static bool IsBannerModel( string modelPath )
	{
		if ( string.IsNullOrEmpty( modelPath ) )
			return false;
		if ( modelPath.Contains( "_frame", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return modelPath.Contains( "survival_modular_flexscreens_0", StringComparison.OrdinalIgnoreCase )
			|| modelPath.Contains( "apex_screen_05", StringComparison.OrdinalIgnoreCase )
			|| modelPath.Contains( "beacon_small_screen_02_off", StringComparison.OrdinalIgnoreCase )
			|| modelPath.Contains( "path_tt_screen_01_off", StringComparison.OrdinalIgnoreCase );
	}

	protected override void OnStart()
	{
		TryInitialize();
	}

	protected override void OnUpdate()
	{
		if ( !_initialized )
		{
			if ( !TryInitialize() )
				return;
		}
		if ( _bannerCount == 0 )
			return;

		var dt = Math.Clamp( Time.Delta, 0.0001f, 0.25f );
		_cycleTime += dt;
		_sessionTime += dt;
		_smoothedFps = _smoothedFps * 0.92f + (1f / dt) * 0.08f;

		var localLegend = ResolveLocalLegend();
		const int ModeCount = 3;
		var totalCycle = ModeDuration * ModeCount;
		var wrapped = _cycleTime % totalCycle;
		var modeIdx = (int)(wrapped / ModeDuration);
		var modeAge = wrapped - modeIdx * ModeDuration;
		var mode = (DisplayMode)Math.Clamp( modeIdx, 0, ModeCount - 1 );
		var prevMode = (DisplayMode)((modeIdx + ModeCount - 1) % ModeCount);
		var inTransition = modeAge < TransitionDuration;

		// Redraw immediately on mode/legend change, at ~20 Hz during the 0.7s slide transition,
		// and at ~3 Hz while steady so live FPS, uptime, props, and players stay fresh with negligible GPU cost.
		var needsRedraw = mode != _lastRenderedMode
			|| localLegend != _lastLocalLegend
			|| (inTransition && _sinceDraw >= 0.05f)
			|| _sinceDraw >= 0.33f;
		if ( !needsRedraw )
			return;

		_sinceDraw = 0f;
		_lastRenderedMode = mode;
		_lastLocalLegend = localLegend;

		var snap = CaptureSessionSnapshot( localLegend );
		var transT = inTransition ? SmoothStep( Math.Clamp( modeAge / TransitionDuration, 0f, 1f ) ) : 1f;
		DrawAllSlots( mode, prevMode, transT, snap, _cycleTime );
	}

	protected override void OnDestroy()
	{
		for ( var i = 0; i < 4; i++ )
		{
			_slotModels[i]?.Delete();
			_slotModels[i] = null;
			_builtModels[i] = null;
			_slotTargets[i]?.Dispose();
			_slotTargets[i] = null;
			_slotMaterials[i] = null;
		}
		_avatarCache.Clear();
	}

	private bool TryInitialize()
	{
		if ( _initialized )
			return true;
		if ( string.IsNullOrEmpty( MapName ) || Scene?.SceneWorld is null )
			return false;
		if ( !ApexWorldBannerRegistry.TryGet( MapName, out var placements ) || placements is null || placements.Count == 0 )
		{
			_initialized = true;
			return false;
		}

		_initialized = true;
		_bannerCount = placements.Count;
		_prettyMapName = FormatPrettyMapName( MapName );

		// Load official s&box & Facepunch 512x512 vector logos shipped with s&box core
		try
		{
			_sboxLogoTex = ResourceLibrary.Get<DecalDefinition>( "decals/sbox.decal" )?.ColorTexture
				?? Texture.Load( "textures/generated/svgsource/e9a88a831d9379f6.vtex", false );
			_facepunchLogoTex = ResourceLibrary.Get<DecalDefinition>( "decals/facepunch-logo.decal" )?.ColorTexture
				?? Texture.Load( "textures/generated/svgsource/6bee579d0b1be3ce.vtex", false );
		}
		catch { }

		var assets = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
		if ( assets is not null )
		{
			_bannerBgTex = assets.LoadUiIcon( "rui/rui_screens/banner_c" );
			_apexLogoTex = assets.LoadUiIcon( "rui/rui_screens/apex_logo" );
		}

		var slots = AssignBannerSlots( placements );
		var slotVerts = new List<Vertex>[4];
		for ( var i = 0; i < 4; i++ )
			slotVerts[i] = [];

		for ( var i = 0; i < placements.Count; i++ )
		{
			var p = placements[i];
			var slotIdx = (int)slots[i];
			AppendBannerQuads( slotVerts[slotIdx], p.Transform, p.RuiMesh );
		}

		for ( var s = 0; s < 4; s++ )
		{
			if ( slotVerts[s].Count < 3 )
				continue;

			_slotUsed[s] = true;
			var isTv = s == (int)BannerSlot.HorizontalTv;
			var rtW = isTv ? 1024 : 512;
			var rtH = isTv ? 512 : 1280;

			var target = Texture.CreateRenderTarget()
				.WithSize( rtW, rtH )
				.WithFormat( ImageFormat.RGBA16161616F )
				.Create( $"r5_world_banner/{MapName}_{s}_{Id}" );
			_slotTargets[s] = target;

			var mat = Material.Create( $"r5_world_banner_{MapName}_{s}_{Id}", "shaders/source1/r5_rui.shader" );
			mat.Set( "g_tColor", target );
			_slotMaterials[s] = mat;

			var verts = slotVerts[s];
			var mesh = new Mesh( mat );
			mesh.CreateVertexBuffer( verts.Count, verts );
			var indices = new int[verts.Count];
			for ( var k = 0; k < indices.Length; k++ )
				indices[k] = k;
			mesh.CreateIndexBuffer( indices.Length, indices );

			var bounds = BBox.FromPoints( verts.Select( v => v.Position ) ).Grow( 16f );
			mesh.Bounds = bounds;

			var mdl = Model.Builder
				.WithName( $"source1/r5/banners/{MapName}_slot{s}.vmdl" )
				.AddMesh( mesh )
				.Create();
			_builtModels[s] = mdl;

			var sm = new SceneModel( Scene.SceneWorld, mdl, global::Transform.Zero );
			sm.Flags.CastShadows = false;
			sm.Flags.IsOpaque = false;
			sm.Flags.IsTranslucent = true;
			_slotModels[s] = sm;
		}

		_cycleTime = 0.8f;
		var initialLegend = ResolveLocalLegend();
		_lastRenderedMode = DisplayMode.SboxBrand;
		_lastLocalLegend = initialLegend;
		DrawAllSlots( DisplayMode.SboxBrand, DisplayMode.LiveTelemetry, 1f, CaptureSessionSnapshot( initialLegend ), _cycleTime );

		Log.Info( $"Apex Legends {MapName}: activated {_bannerCount} s&box-themed arena banners across {_slotUsed.Count( x => x )} batched display slots" );
		return true;
	}

	private SessionSnapshot CaptureSessionSnapshot( ApexLegendId localLegend )
	{
		var localWeapon = ResolveLocalWeaponName();
		var players = new List<PlayerCardInfo>();
		try
		{
			var localId = Connection.Local?.SteamId ?? 0UL;
			foreach ( var conn in Connection.All )
			{
				var isLocal = conn == Connection.Local || (localId != 0 && conn.SteamId == localId);
				var name = string.IsNullOrWhiteSpace( conn.DisplayName ) ? "PLAYER" : conn.DisplayName;
				if ( name.Length > 15 ) name = name[..15];
				players.Add( new PlayerCardInfo(
					name,
					conn.SteamId,
					(int)MathF.Round( MathF.Max( 0f, conn.Ping ) ),
					conn.IsHost,
					isLocal ? localLegend : ApexLegendId.Wraith,
					isLocal ? localWeapon : "SANDBOX" ) );
			}
			// Put local/host player first so they headline the Center banner
			players.Sort( ( a, b ) =>
			{
				var aScore = (a.SteamId == localId ? 2 : 0) + (a.IsHost ? 1 : 0);
				var bScore = (b.SteamId == localId ? 2 : 0) + (b.IsHost ? 1 : 0);
				return bScore.CompareTo( aScore );
			} );
		}
		catch { }

		if ( players.Count == 0 )
		{
			var fallbackName = Connection.Local?.DisplayName;
			if ( string.IsNullOrWhiteSpace( fallbackName ) ) fallbackName = "SANDBOX PLAYER";
			players.Add( new PlayerCardInfo( fallbackName, Connection.Local?.SteamId ?? 0UL, 0, true, localLegend, localWeapon ) );
		}

		var propCount = 0;
		var npcCount = 0;
		try
		{
			if ( Scene is not null )
			{
				propCount = Scene.GetAllComponents<Prop>().Count();
				npcCount = Scene.GetAllComponents<NavMeshAgent>().Count();
			}
		}
		catch { }

		var secs = (int)_sessionTime;
		var uptime = $"{secs / 60:00}:{secs % 60:00}";
		return new SessionSnapshot(
			Math.Max( players.Count, 1 ),
			propCount,
			npcCount,
			Math.Clamp( (int)MathF.Round( _smoothedFps ), 1, 999 ),
			uptime,
			localWeapon,
			localLegend,
			players.ToArray() );
	}

	private Texture GetPlayerAvatar( ulong steamId )
	{
		if ( steamId == 0 )
			return null;
		if ( _avatarCache.TryGetValue( steamId, out var cached ) )
			return cached;
		try
		{
			var tex = Texture.LoadAvatar( (long)steamId );
			_avatarCache[steamId] = tex;
			return tex;
		}
		catch
		{
			_avatarCache[steamId] = null;
			return null;
		}
	}

	private static BannerSlot[] AssignBannerSlots( List<ApexWorldBannerPlacement> placements )
	{
		var n = placements.Count;
		var slots = new BannerSlot[n];
		var isVertical = new bool[n];
		var centers = new Vector3[n];
		var frontNormals = new Vector3[n];
		var rightAxes = new Vector3[n];

		for ( var i = 0; i < n; i++ )
		{
			var mesh = placements[i].RuiMesh;
			var xf = placements[i].Transform;
			var uMin = float.MaxValue;
			var uMax = float.MinValue;
			var vMin = float.MaxValue;
			var vMax = float.MinValue;
			var avgPos = Vector3.Zero;
			var vCount = 0;
			foreach ( var v in mesh.Vertices )
			{
				avgPos += xf.PointToWorld( v );
				vCount++;
			}
			centers[i] = vCount > 0 ? avgPos / vCount : xf.Position;

			Vector3 localNormal = Vector3.Right;
			Vector3 localRight = Vector3.Forward;
			foreach ( var f in mesh.Faces )
			{
				foreach ( var uv in f.UVs )
				{
					if ( uv.x < uMin ) uMin = uv.x;
					if ( uv.x > uMax ) uMax = uv.x;
					if ( uv.y < vMin ) vMin = uv.y;
					if ( uv.y > vMax ) vMax = uv.y;
				}
				if ( f.A >= 0 && f.A < mesh.Vertices.Length && f.B >= 0 && f.B < mesh.Vertices.Length && f.C >= 0 && f.C < mesh.Vertices.Length )
				{
					var a = mesh.Vertices[f.A];
					var b = mesh.Vertices[f.B];
					var c = mesh.Vertices[f.C];
					localNormal = Vector3.Cross( b - a, c - a ).Normal;
					var du1 = f.UVs[1].x - f.UVs[0].x;
					var du2 = f.UVs[2].x - f.UVs[0].x;
					localRight = MathF.Abs( du1 ) >= MathF.Abs( du2 )
						? ((b - a) * (du1 >= 0 ? 1f : -1f)).Normal
						: ((c - a) * (du2 >= 0 ? 1f : -1f)).Normal;
					break;
				}
			}

			frontNormals[i] = xf.NormalToWorld( localNormal ).Normal;
			rightAxes[i] = xf.NormalToWorld( localRight ).Normal;
			var aspect = (vMax - vMin) > 1e-4f ? (uMax - uMin) / (vMax - vMin) : 1f;
			isVertical[i] = aspect < 1.1f;
			slots[i] = isVertical[i] ? BannerSlot.Center : BannerSlot.HorizontalTv;
		}

		// Group nearby parallel vertical banners into Left / Center / Right triplets.
		var visited = new bool[n];
		for ( var i = 0; i < n; i++ )
		{
			if ( visited[i] || !isVertical[i] )
				continue;

			var cluster = new List<int> { i };
			visited[i] = true;
			var queue = new Queue<int>();
			queue.Enqueue( i );

			while ( queue.Count > 0 )
			{
				var cur = queue.Dequeue();
				for ( var j = 0; j < n; j++ )
				{
					if ( visited[j] || !isVertical[j] )
						continue;
					if ( centers[cur].DistanceSquared( centers[j] ) > 750f * 750f )
						continue;
					var dot = MathF.Abs( Vector3.Dot( frontNormals[cur], frontNormals[j] ) );
					if ( dot < 0.85f )
						continue;
					visited[j] = true;
					cluster.Add( j );
					queue.Enqueue( j );
				}
			}

			if ( cluster.Count == 1 )
			{
				slots[cluster[0]] = BannerSlot.Center;
				continue;
			}

			var centroid = Vector3.Zero;
			foreach ( var idx in cluster )
				centroid += centers[idx];
			centroid /= cluster.Count;

			var axis = rightAxes[cluster[0]];
			cluster.Sort( ( a, b ) =>
				Vector3.Dot( centers[a] - centroid, axis ).CompareTo( Vector3.Dot( centers[b] - centroid, axis ) ) );

			if ( cluster.Count == 2 )
			{
				slots[cluster[0]] = BannerSlot.Left;
				slots[cluster[1]] = BannerSlot.Right;
			}
			else
			{
				for ( var k = 0; k < cluster.Count; k++ )
				{
					var frac = k / (float)(cluster.Count - 1);
					slots[cluster[k]] = frac < 0.34f ? BannerSlot.Left : (frac > 0.66f ? BannerSlot.Right : BannerSlot.Center);
				}
			}
		}

		return slots;
	}

	private static void AppendBannerQuads( List<Vertex> outVerts, Transform xf, ApexRuiMeshData ruiMesh )
	{
		if ( ruiMesh.Faces is null || ruiMesh.Vertices is null )
			return;

		foreach ( var face in ruiMesh.Faces )
		{
			if ( face.A < 0 || face.A >= ruiMesh.Vertices.Length
				|| face.B < 0 || face.B >= ruiMesh.Vertices.Length
				|| face.C < 0 || face.C >= ruiMesh.Vertices.Length
				|| face.UVs is not { Length: >= 4 } )
				continue;

			var a = ruiMesh.Vertices[face.A];
			var b = ruiMesh.Vertices[face.B];
			var c = ruiMesh.Vertices[face.C];
			var localNormal = Vector3.Cross( b - a, c - a ).Normal;
			if ( localNormal.LengthSquared < 1e-6f )
				continue;

			var bias = localNormal * SurfaceBias;
			a += bias; b += bias; c += bias;
			var d = FourthCorner( a, b, c, face.UVs );

			var uMin = MathF.Min( MathF.Min( face.UVs[0].x, face.UVs[1].x ), MathF.Min( face.UVs[2].x, face.UVs[3].x ) );
			var uMax = MathF.Max( MathF.Max( face.UVs[0].x, face.UVs[1].x ), MathF.Max( face.UVs[2].x, face.UVs[3].x ) );
			var vMin = MathF.Min( MathF.Min( face.UVs[0].y, face.UVs[1].y ), MathF.Min( face.UVs[2].y, face.UVs[3].y ) );
			var vMax = MathF.Max( MathF.Max( face.UVs[0].y, face.UVs[1].y ), MathF.Max( face.UVs[2].y, face.UVs[3].y ) );
			var invU = (uMax - uMin) > 1e-4f ? 1f / (uMax - uMin) : 1f;
			var invV = (vMax - vMin) > 1e-4f ? 1f / (vMax - vMin) : 1f;

			Span<Vector3> worldPts =
			[
				xf.PointToWorld( a ),
				xf.PointToWorld( b ),
				xf.PointToWorld( c ),
				xf.PointToWorld( d ),
			];
			Span<Vector2> normUvs =
			[
				new( (face.UVs[0].x - uMin) * invU, (face.UVs[0].y - vMin) * invV ),
				new( (face.UVs[1].x - uMin) * invU, (face.UVs[1].y - vMin) * invV ),
				new( (face.UVs[2].x - uMin) * invU, (face.UVs[2].y - vMin) * invV ),
				new( (face.UVs[3].x - uMin) * invU, (face.UVs[3].y - vMin) * invV ),
			];

			var worldNormal = xf.NormalToWorld( localNormal ).Normal;
			var worldTan = Vector3.Cross( worldNormal, MathF.Abs( worldNormal.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;

			foreach ( var idx in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3] )
				outVerts.Add( new Vertex( worldPts[idx], worldNormal, worldTan, normUvs[idx] ) );
		}
	}

	private static Vector3 FourthCorner( Vector3 a, Vector3 b, Vector3 c, Vector2[] uv )
	{
		var du1 = uv[1] - uv[0];
		var du2 = uv[2] - uv[0];
		var det = du1.x * du2.y - du1.y * du2.x;
		if ( MathF.Abs( det ) < 1e-6f ) return a + c - b;
		var u = ((b - a) * du2.y - (c - a) * du1.y) / det;
		var v = ((c - a) * du1.x - (b - a) * du2.x) / det;
		var d = uv[3] - uv[0];
		return a + u * d.x + v * d.y;
	}

	// Official s&box & Facepunch palette (converted cleanly from sRGB -> linear for RGBA16F render targets)
	private static Color SboxBlue( float a = 1f, float boost = 1f ) => Srgb( 0.196f, 0.451f, 0.922f, a, boost );   // #3273EB
	private static Color SboxCyan( float a = 1f, float boost = 1f ) => Srgb( 0.220f, 0.780f, 1.000f, a, boost );   // #38C7FF
	private static Color FpRed( float a = 1f, float boost = 1f ) => Srgb( 0.925f, 0.110f, 0.141f, a, boost );      // #EC1C24
	private static Color Gold( float a = 1f, float boost = 1f ) => Srgb( 0.980f, 0.765f, 0.196f, a, boost );       // #FAC332
	private static Color Mint( float a = 1f, float boost = 1f ) => Srgb( 0.220f, 0.890f, 0.560f, a, boost );       // #38E38F
	private static Color InkDark( float a = 0.96f ) => Srgb( 0.045f, 0.062f, 0.105f, a );                          // #0B101B
	private static Color CardBg( float a = 0.88f ) => Srgb( 0.075f, 0.102f, 0.165f, a );                           // #131A2A
	private static Color TextWhite( float a = 1f ) => Srgb( 0.960f, 0.975f, 1.000f, a );
	private static Color TextMuted( float a = 0.92f ) => Srgb( 0.620f, 0.700f, 0.840f, a );

	private void DrawAllSlots( DisplayMode mode, DisplayMode prevMode, float transT, SessionSnapshot snap, float time )
	{
		for ( var s = 0; s < 4; s++ )
		{
			if ( !_slotUsed[s] || _slotTargets[s] is not { } target )
				continue;

			var slot = (BannerSlot)s;
			var w = (float)target.Width;
			var h = (float)target.Height;

			using var painter = Painter.Begin( target );
			painter.Clear( Color.Transparent );

			if ( transT < 0.999f )
			{
				using ( painter.Scope() )
				{
					painter.Translate( new Vector2( 0f, -h * transT ) );
					DrawSlotContent( painter, slot, prevMode, w, h, snap, time );
				}
				using ( painter.Scope() )
				{
					painter.Translate( new Vector2( 0f, h * (1f - transT) ) );
					DrawSlotContent( painter, slot, mode, w, h, snap, time );
				}
			}
			else
			{
				DrawSlotContent( painter, slot, mode, w, h, snap, time );
			}
		}
	}

	private void DrawSlotContent( Painter painter, BannerSlot slot, DisplayMode mode, float w, float h, SessionSnapshot snap, float time )
	{
		if ( slot == BannerSlot.HorizontalTv )
		{
			DrawHorizontalScreen( painter, mode, w, h, snap, time );
			return;
		}

		switch ( mode )
		{
			case DisplayMode.SboxBrand:
				if ( slot == BannerSlot.Center )
					DrawVerticalSboxHero( painter, w, h, snap, time );
				else if ( slot == BannerSlot.Left )
					DrawVerticalLiveStats( painter, w, h, snap, time, header: "LIVE SESSION", accent: SboxBlue( 1f, 1.15f ) );
				else
					DrawVerticalFacepunchCard( painter, w, h, snap, time );
				break;

			case DisplayMode.LivePlayers:
				if ( slot == BannerSlot.Center )
				{
					var mainPlayer = snap.Players[0];
					var badge = mainPlayer.IsHost ? "SERVER HOST" : "PLAYER";
					DrawVerticalPlayerCard( painter, mainPlayer, badge, SboxBlue( 1f, 1.15f ), w, h, snap, time );
				}
				else if ( slot == BannerSlot.Left )
				{
					if ( snap.Players.Length >= 2 )
						DrawVerticalPlayerCard( painter, snap.Players[1], "CONNECTED", SboxCyan( 1f, 1.10f ), w, h, snap, time );
					else
						DrawVerticalActiveLegendCard( painter, snap, w, h, time );
				}
				else
				{
					if ( snap.Players.Length >= 3 )
						DrawVerticalPlayerCard( painter, snap.Players[2], "CONNECTED", SboxCyan( 1f, 1.10f ), w, h, snap, time );
					else
						DrawVerticalLoadoutCard( painter, snap, w, h, time );
				}
				break;

			case DisplayMode.LiveTelemetry:
				if ( slot == BannerSlot.Center )
					DrawVerticalLiveStats( painter, w, h, snap, time, header: "S&BOX TELEMETRY", accent: SboxCyan( 1f, 1.10f ) );
				else if ( slot == BannerSlot.Left )
					DrawVerticalSandboxPromo( painter, w, h, snap, time );
				else
					DrawVerticalApexCrossoverCard( painter, w, h, snap, time );
				break;
		}
	}

	private void DrawBannerBackdrop( Painter painter, float w, float h, Color bgTint, Color accentCol, float time )
	{
		// Rich dark obsidian LED panel backing
		FillRect( painter, new Rect( 0, 0, w, h ), InkDark( 0.96f ) );

		// Subtle geometric pattern from real Apex banner backdrop tinted in s&box blue / Facepunch red
		if ( _bannerBgTex is { IsValid: true } bg )
			painter.Texture( bg, new Rect( 0, 0, w, h ), bgTint );

		// Fine LED matrix scanlines + soft sweeping highlight beam
		var scanCol = Srgb( 0.7f, 0.85f, 1f, 0.03f );
		for ( var y = 0f; y < h; y += 14f )
			FillRect( painter, new Rect( 0, y, w, 3f ), scanCol );

		var sweepY = ((time * 0.16f) % 1.4f - 0.2f) * h;
		FillRect( painter, new Rect( 0, sweepY, w, h * 0.05f ), new Color( accentCol.r, accentCol.g, accentCol.b, 0.14f ) );

		// Crisp top & bottom LED accent bars + glowing inner frame border
		FillRect( painter, new Rect( 0, 0, w, h * 0.022f ), accentCol );
		FillRect( painter, new Rect( 0, h * 0.978f, w, h * 0.022f ), accentCol );
		var edgeCol = new Color( accentCol.r, accentCol.g, accentCol.b, 0.55f );
		FillRect( painter, new Rect( 10f, h * 0.028f, 4f, h * 0.944f ), edgeCol );
		FillRect( painter, new Rect( w - 14f, h * 0.028f, 4f, h * 0.944f ), edgeCol );
	}

	private void DrawVerticalSboxHero( Painter painter, float w, float h, SessionSnapshot snap, float time )
	{
		var blue = SboxBlue( 1f, 1.2f );
		var cyan = SboxCyan( 1f, 1.1f );
		DrawBannerBackdrop( painter, w, h, Srgb( 0.12f, 0.30f, 0.72f, 0.42f ), blue, time );

		// Top badge bar
		var topBar = new Rect( 24f, h * 0.048f, w - 48f, 76f );
		FillRect( painter, topBar, blue );
		ApexRuiText.DrawString( painter, "S&BOX SANDBOX", topBar.Shrink( 16f, 8f ), 50f, TextWhite(), align: 1, fontId: 1 );

		// Center hero panel with official 512x512 s&box logo
		var heroCard = new Rect( 24f, h * 0.145f, w - 48f, h * 0.56f );
		FillRect( painter, heroCard, CardBg( 0.90f ) );
		FillRect( painter, new Rect( heroCard.Left, heroCard.Top, heroCard.Width, 5f ), cyan );
		FillRect( painter, new Rect( heroCard.Left, heroCard.Bottom - 5f, heroCard.Width, 5f ), blue );

		if ( _sboxLogoTex is { IsValid: true } logo )
		{
			var sz = w * 0.54f;
			var lx = (w - sz) * 0.5f;
			var ly = heroCard.Top + 56f;
			FillRect( painter, new Rect( lx - 10f, ly - 10f, sz + 20f, sz + 20f ), SboxBlue( 0.25f, 1.3f ) );
			painter.Texture( logo, new Rect( lx, ly, sz, sz ), Color.White );
		}

		ApexRuiText.DrawString( painter, "S&BOX", new Rect( 30f, heroCard.Top + 375f, w - 60f, 108f ), 96f, TextWhite(), align: 1, fontId: 1 );
		FillRect( painter, new Rect( w * 0.22f, heroCard.Top + 495f, w * 0.56f, 5f ), cyan );
		ApexRuiText.DrawString( painter, _prettyMapName, new Rect( 30f, heroCard.Top + 520f, w - 60f, 72f ), 48f, cyan, align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, "SOURCE 1 MOUNT", new Rect( 30f, heroCard.Top + 600f, w - 60f, 54f ), 34f, TextMuted(), align: 1, fontId: 1 );

		// Bottom live status pills
		var statBar = new Rect( 24f, h * 0.735f, w - 48f, 118f );
		FillRect( painter, statBar, CardBg( 0.92f ) );
		FillRect( painter, new Rect( statBar.Left, statBar.Top, 8f, statBar.Height ), Mint() );
		var playerLabel = snap.PlayerCount == 1 ? "1 PLAYER ONLINE" : $"{snap.PlayerCount} PLAYERS ONLINE";
		ApexRuiText.DrawString( painter, playerLabel, new Rect( statBar.Left + 22f, statBar.Top + 14f, statBar.Width - 36f, 48f ), 36f, Mint(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, $"{snap.Fps} FPS  //  {snap.UptimeText}", new Rect( statBar.Left + 22f, statBar.Top + 64f, statBar.Width - 36f, 44f ), 32f, TextWhite(), align: 1, fontId: 1 );

		ApexRuiText.DrawString( painter, "HOLD [Q] TO SPAWN", new Rect( 24f, h * 0.875f, w - 48f, 60f ), 34f, SboxCyan( 0.95f ), align: 1, fontId: 1 );
	}

	private void DrawVerticalFacepunchCard( Painter painter, float w, float h, SessionSnapshot snap, float time )
	{
		var red = FpRed( 1f, 1.2f );
		DrawBannerBackdrop( painter, w, h, Srgb( 0.55f, 0.08f, 0.10f, 0.42f ), red, time );

		var topBar = new Rect( 24f, h * 0.048f, w - 48f, 76f );
		FillRect( painter, topBar, red );
		ApexRuiText.DrawString( painter, "FACEPUNCH", topBar.Shrink( 16f, 8f ), 52f, TextWhite(), align: 1, fontId: 1 );

		var heroCard = new Rect( 24f, h * 0.155f, w - 48f, h * 0.54f );
		FillRect( painter, heroCard, CardBg( 0.90f ) );
		FillRect( painter, new Rect( heroCard.Left, heroCard.Top, heroCard.Width, 5f ), red );

		if ( _facepunchLogoTex is { IsValid: true } fp )
		{
			var sz = w * 0.54f;
			var lx = (w - sz) * 0.5f;
			var ly = heroCard.Top + 56f;
			painter.Texture( fp, new Rect( lx, ly, sz, sz ), FpRed( 1f, 1.25f ) );
		}

		ApexRuiText.DrawString( painter, "SOURCE 2", new Rect( 30f, heroCard.Top + 375f, w - 60f, 86f ), 70f, TextWhite(), align: 1, fontId: 1 );
		FillRect( painter, new Rect( w * 0.22f, heroCard.Top + 474f, w * 0.56f, 5f ), red );
		ApexRuiText.DrawString( painter, "REAL-TIME ENGINE", new Rect( 30f, heroCard.Top + 498f, w - 60f, 56f ), 36f, TextMuted(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, _prettyMapName, new Rect( 30f, heroCard.Top + 564f, w - 60f, 60f ), 40f, red, align: 1, fontId: 1 );

		var footerCard = new Rect( 24f, h * 0.74f, w - 48f, 130f );
		FillRect( painter, footerCard, CardBg( 0.90f ) );
		FillRect( painter, new Rect( footerCard.Left, footerCard.Top, 8f, footerCard.Height ), red );
		ApexRuiText.DrawString( painter, "HOSTED BY", new Rect( footerCard.Left + 20f, footerCard.Top + 16f, footerCard.Width - 34f, 40f ), 28f, TextMuted(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, snap.Players[0].Name.ToUpperInvariant(), new Rect( footerCard.Left + 20f, footerCard.Top + 60f, footerCard.Width - 34f, 56f ), 44f, TextWhite(), align: 1, fontId: 1 );
	}

	private void DrawVerticalPlayerCard( Painter painter, PlayerCardInfo p, string headerTitle, Color accent, float w, float h, SessionSnapshot snap, float time )
	{
		DrawBannerBackdrop( painter, w, h, Srgb( 0.12f, 0.28f, 0.65f, 0.38f ), accent, time );

		// Header ribbon
		var headerRect = new Rect( 24f, h * 0.045f, w - 48f, 84f );
		FillRect( painter, headerRect, accent );
		ApexRuiText.DrawString( painter, headerTitle, headerRect.Shrink( 16f, 8f ), 52f, TextWhite(), align: 1, fontId: 1 );

		// Real Steam Avatar frame (falls back to active Legend portrait if Steam avatar unavailable)
		var frameRect = new Rect( 34f, h * 0.135f, w - 68f, w - 68f );
		FillRect( painter, frameRect.Grow( 6f ), accent );
		FillRect( painter, frameRect, InkDark( 1f ) );

		var avatar = GetPlayerAvatar( p.SteamId );
		if ( avatar is { IsValid: true } )
			painter.Texture( avatar, frameRect, Color.White );
		else if ( ApexLegendCatalog.LoadPortraitTexture( p.Legend ) is { IsValid: true } legTex )
			painter.Texture( legTex, frameRect, Color.White );

		// Crisp s&box badge in bottom-right corner of avatar
		if ( _sboxLogoTex is { IsValid: true } sbox )
			painter.Texture( sbox, new Rect( frameRect.Right - 78f, frameRect.Bottom - 78f, 68f, 68f ), Color.White );

		// Player nameplate
		var nameCard = new Rect( 24f, frameRect.Bottom + 24f, w - 48f, 152f );
		FillRect( painter, nameCard, CardBg( 0.92f ) );
		FillRect( painter, new Rect( nameCard.Left, nameCard.Top, 8f, nameCard.Height ), accent );
		ApexRuiText.DrawString( painter, p.Name.ToUpperInvariant(), new Rect( nameCard.Left + 20f, nameCard.Top + 16f, nameCard.Width - 32f, 68f ), 54f, TextWhite(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, p.IsHost ? "S&BOX HOST" : "S&BOX PLAYER", new Rect( nameCard.Left + 20f, nameCard.Top + 90f, nameCard.Width - 32f, 44f ), 32f, SboxCyan(), align: 1, fontId: 1 );

		// Live player stat rows
		var y = nameCard.Bottom + 20f;
		var legDef = ApexLegendCatalog.Get( p.Legend );
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "ACTIVE LEGEND", legDef.Name.ToUpperInvariant(), accent );
		y += 122f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "EQUIPPED", p.WeaponName.ToUpperInvariant(), Gold() );
		y += 122f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "PING // PLAYERS", $"{p.PingMs} MS  //  {snap.PlayerCount} ONLINE", Mint() );
	}

	private void DrawVerticalActiveLegendCard( Painter painter, SessionSnapshot snap, float w, float h, float time )
	{
		var def = ApexLegendCatalog.Get( snap.LocalLegend );
		var legCol = Srgb( def.Accent.r, def.Accent.g, def.Accent.b, 1f, 1.1f );
		DrawBannerBackdrop( painter, w, h, Srgb( def.Accent.r * 0.45f, def.Accent.g * 0.45f, def.Accent.b * 0.45f, 0.36f ), legCol, time );

		var headerRect = new Rect( 24f, h * 0.045f, w - 48f, 84f );
		FillRect( painter, headerRect, legCol );
		ApexRuiText.DrawString( painter, "ACTIVE LEGEND", headerRect.Shrink( 16f, 8f ), 48f, InkDark( 1f ), align: 1, fontId: 1, shadowAlpha: 0.1f );

		var frameRect = new Rect( 34f, h * 0.135f, w - 68f, w - 68f );
		FillRect( painter, frameRect.Grow( 6f ), legCol );
		FillRect( painter, frameRect, InkDark( 1f ) );
		if ( ApexLegendCatalog.LoadPortraitTexture( def.Id ) is { IsValid: true } portrait )
			painter.Texture( portrait, frameRect, Color.White );

		var nameCard = new Rect( 24f, frameRect.Bottom + 24f, w - 48f, 146f );
		FillRect( painter, nameCard, CardBg( 0.92f ) );
		FillRect( painter, new Rect( nameCard.Left, nameCard.Top, 8f, nameCard.Height ), legCol );
		ApexRuiText.DrawString( painter, def.Name.ToUpperInvariant(), new Rect( nameCard.Left + 20f, nameCard.Top + 16f, nameCard.Width - 32f, 68f ), 56f, TextWhite(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, def.Class.ToString().ToUpperInvariant(), new Rect( nameCard.Left + 20f, nameCard.Top + 88f, nameCard.Width - 32f, 44f ), 34f, legCol, align: 1, fontId: 1 );

		var y = nameCard.Bottom + 20f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "TACTICAL [Q]", def.TacticalName.ToUpperInvariant(), SboxCyan() );
		y += 122f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "ULTIMATE [Z]", def.UltimateName.ToUpperInvariant(), Gold() );
		y += 122f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "PASSIVE", def.PassiveName.ToUpperInvariant(), legCol );
	}

	private void DrawVerticalLoadoutCard( Painter painter, SessionSnapshot snap, float w, float h, float time )
	{
		var blue = SboxBlue( 1f, 1.2f );
		DrawBannerBackdrop( painter, w, h, Srgb( 0.12f, 0.30f, 0.70f, 0.38f ), blue, time );

		var headerRect = new Rect( 24f, h * 0.045f, w - 48f, 84f );
		FillRect( painter, headerRect, blue );
		ApexRuiText.DrawString( painter, "SANDBOX STATUS", headerRect.Shrink( 16f, 8f ), 46f, TextWhite(), align: 1, fontId: 1 );

		if ( _sboxLogoTex is { IsValid: true } logo )
		{
			var sz = 168f;
			painter.Texture( logo, new Rect( (w - sz) * 0.5f, h * 0.145f, sz, sz ), Color.White );
		}

		var y = h * 0.31f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 128f ), "CURRENT MAP", _prettyMapName, SboxCyan() );
		y += 146f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 128f ), "ACTIVE WEAPON", snap.LocalWeapon.ToUpperInvariant(), Gold() );
		y += 146f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 128f ), "LIVE FPS", $"{snap.Fps} FPS", Mint() );
		y += 146f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 128f ), "SPAWNED PROPS", snap.PropCount.ToString(), blue );
		y += 146f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 128f ), "SESSION TIME", snap.UptimeText, SboxCyan() );
	}

	private void DrawVerticalLiveStats( Painter painter, float w, float h, SessionSnapshot snap, float time, string header, Color accent )
	{
		DrawBannerBackdrop( painter, w, h, Srgb( 0.10f, 0.28f, 0.68f, 0.40f ), accent, time );

		var headerRect = new Rect( 24f, h * 0.048f, w - 48f, 82f );
		FillRect( painter, headerRect, accent );
		ApexRuiText.DrawString( painter, header, headerRect.Shrink( 16f, 8f ), 48f, TextWhite(), align: 1, fontId: 1 );

		// Small s&box logo + live indicator pill
		var pill = new Rect( 24f, h * 0.142f, w - 48f, 92f );
		FillRect( painter, pill, CardBg( 0.90f ) );
		if ( _sboxLogoTex is { IsValid: true } logo )
			painter.Texture( logo, new Rect( pill.Left + 18f, pill.Top + 14f, 64f, 64f ), Color.White );
		ApexRuiText.DrawString( painter, "S&BOX LIVE", new Rect( pill.Left + 98f, pill.Top + 10f, pill.Width - 114f, 44f ), 36f, TextWhite(), align: 0, fontId: 1 );
		ApexRuiText.DrawString( painter, _prettyMapName, new Rect( pill.Left + 98f, pill.Top + 50f, pill.Width - 114f, 34f ), 26f, SboxCyan(), align: 0, fontId: 1 );

		var y = pill.Bottom + 24f;
		DrawBigMetricTile( painter, new Rect( 24f, y, w - 48f, 152f ), "PLAYERS ONLINE", snap.PlayerCount.ToString(), Mint() );
		y += 170f;
		DrawBigMetricTile( painter, new Rect( 24f, y, w - 48f, 152f ), "PERFORMANCE", $"{snap.Fps} FPS", SboxCyan() );
		y += 170f;
		DrawBigMetricTile( painter, new Rect( 24f, y, w - 48f, 152f ), "SPAWNED PROPS", snap.PropCount.ToString(), SboxBlue( 1f, 1.2f ) );
		y += 170f;
		DrawBigMetricTile( painter, new Rect( 24f, y, w - 48f, 152f ), "SESSION UPTIME", snap.UptimeText, Gold() );
		y += 170f;
		DrawStatTile( painter, new Rect( 24f, y, w - 48f, 108f ), "ACTIVE NPCS", snap.NpcCount.ToString(), FpRed( 1f, 1.15f ) );
	}

	private void DrawVerticalSandboxPromo( Painter painter, float w, float h, SessionSnapshot snap, float time )
	{
		var blue = SboxBlue( 1f, 1.2f );
		DrawBannerBackdrop( painter, w, h, Srgb( 0.12f, 0.32f, 0.78f, 0.44f ), blue, time );

		var topBar = new Rect( 24f, h * 0.048f, w - 48f, 78f );
		FillRect( painter, topBar, blue );
		ApexRuiText.DrawString( painter, "SANDBOX MODE", topBar.Shrink( 16f, 8f ), 48f, TextWhite(), align: 1, fontId: 1 );

		if ( _sboxLogoTex is { IsValid: true } logo )
		{
			var sz = w * 0.50f;
			painter.Texture( logo, new Rect( (w - sz) * 0.5f, h * 0.16f, sz, sz ), Color.White );
		}

		ApexRuiText.DrawString( painter, "BUILD", new Rect( 24f, h * 0.40f, w - 48f, 92f ), 84f, TextWhite(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, "ANYTHING", new Rect( 24f, h * 0.48f, w - 48f, 92f ), 76f, SboxCyan(), align: 1, fontId: 1 );
		FillRect( painter, new Rect( w * 0.20f, h * 0.575f, w * 0.60f, 5f ), blue );

		DrawStatTile( painter, new Rect( 24f, h * 0.61f, w - 48f, 118f ), "SPAWN MENU", "HOLD [Q]", SboxCyan() );
		DrawStatTile( painter, new Rect( 24f, h * 0.72f, w - 48f, 118f ), "APEX TAB", "WEAPONS // LEGENDS", Gold() );
		DrawStatTile( painter, new Rect( 24f, h * 0.83f, w - 48f, 118f ), "SERVER HOST", snap.Players[0].Name.ToUpperInvariant(), Mint() );
	}

	private void DrawVerticalApexCrossoverCard( Painter painter, float w, float h, SessionSnapshot snap, float time )
	{
		var red = FpRed( 1f, 1.2f );
		DrawBannerBackdrop( painter, w, h, Srgb( 0.52f, 0.08f, 0.12f, 0.40f ), red, time );

		var topBar = new Rect( 24f, h * 0.048f, w - 48f, 78f );
		FillRect( painter, topBar, red );
		ApexRuiText.DrawString( painter, "S&BOX X APEX", topBar.Shrink( 16f, 8f ), 48f, TextWhite(), align: 1, fontId: 1 );

		if ( _apexLogoTex is { IsValid: true } apex )
		{
			var lw = w * 0.70f;
			var lh = lw * (407f / 562f);
			painter.Texture( apex, new Rect( (w - lw) * 0.5f, h * 0.17f, lw, lh ), TextWhite() );
		}

		ApexRuiText.DrawString( painter, "MOUNTED IN", new Rect( 24f, h * 0.41f, w - 48f, 54f ), 36f, TextMuted(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, "S&BOX", new Rect( 24f, h * 0.46f, w - 48f, 102f ), 92f, SboxBlue( 1f, 1.25f ), align: 1, fontId: 1 );
		FillRect( painter, new Rect( w * 0.20f, h * 0.56f, w * 0.60f, 5f ), red );

		if ( _sboxLogoTex is { IsValid: true } sbox )
		{
			var sz = 132f;
			painter.Texture( sbox, new Rect( (w - sz) * 0.5f, h * 0.60f, sz, sz ), Color.White );
		}

		ApexRuiText.DrawString( painter, _prettyMapName, new Rect( 24f, h * 0.75f, w - 48f, 68f ), 44f, TextWhite(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, $"{snap.PlayerCount} ONLINE  //  {snap.Fps} FPS", new Rect( 24f, h * 0.83f, w - 48f, 54f ), 34f, SboxCyan(), align: 1, fontId: 1 );
	}

	private void DrawHorizontalScreen( Painter painter, DisplayMode mode, float w, float h, SessionSnapshot snap, float time )
	{
		var accent = mode == DisplayMode.LiveTelemetry ? SboxCyan( 1f, 1.1f ) : SboxBlue( 1f, 1.2f );
		DrawBannerBackdrop( painter, w, h, Srgb( 0.10f, 0.28f, 0.68f, 0.40f ), accent, time );

		if ( mode == DisplayMode.SboxBrand )
		{
			if ( _sboxLogoTex is { IsValid: true } logo )
			{
				var sz = h * 0.58f;
				painter.Texture( logo, new Rect( w * 0.08f, (h - sz) * 0.5f, sz, sz ), Color.White );
			}
			var tx = w * 0.41f;
			var tw = w * 0.54f;
			ApexRuiText.DrawString( painter, "S&BOX SANDBOX", new Rect( tx, h * 0.18f, tw, 110f ), 82f, TextWhite(), align: 0, fontId: 1 );
			FillRect( painter, new Rect( tx, h * 0.46f, tw * 0.85f, 5f ), accent );
			ApexRuiText.DrawString( painter, _prettyMapName, new Rect( tx, h * 0.52f, tw, 76f ), 52f, SboxCyan(), align: 0, fontId: 1 );
			ApexRuiText.DrawString( painter, $"{snap.PlayerCount} ONLINE  //  {snap.Fps} FPS  //  {snap.UptimeText}", new Rect( tx, h * 0.70f, tw, 56f ), 36f, Mint(), align: 0, fontId: 1 );
			return;
		}

		if ( mode == DisplayMode.LivePlayers )
		{
			var p = snap.Players[0];
			var pSz = h * 0.72f;
			var pRect = new Rect( w * 0.06f, (h - pSz) * 0.5f, pSz, pSz );
			FillRect( painter, pRect.Grow( 5f ), accent );
			FillRect( painter, pRect, InkDark( 1f ) );
			var avatar = GetPlayerAvatar( p.SteamId );
			if ( avatar is { IsValid: true } )
				painter.Texture( avatar, pRect, Color.White );
			else if ( ApexLegendCatalog.LoadPortraitTexture( p.Legend ) is { IsValid: true } legTex )
				painter.Texture( legTex, pRect, Color.White );

			var tx = pRect.Right + 40f;
			var tw = w - tx - 38f;
			FillRect( painter, new Rect( tx, h * 0.14f, tw, 64f ), accent );
			ApexRuiText.DrawString( painter, p.IsHost ? "S&BOX SERVER HOST" : "NOW PLAYING", new Rect( tx + 16f, h * 0.14f, tw - 32f, 64f ), 42f, TextWhite(), align: 0, fontId: 1 );
			ApexRuiText.DrawString( painter, p.Name.ToUpperInvariant(), new Rect( tx, h * 0.34f, tw, 96f ), 68f, TextWhite(), align: 0, fontId: 1 );
			ApexRuiText.DrawString( painter, $"{ApexLegendCatalog.Get( p.Legend ).Name.ToUpperInvariant()}  //  {p.WeaponName.ToUpperInvariant()}", new Rect( tx, h * 0.58f, tw, 58f ), 38f, Gold(), align: 0, fontId: 1 );
			ApexRuiText.DrawString( painter, $"PING {p.PingMs} MS  //  {snap.PlayerCount} PLAYERS ONLINE", new Rect( tx, h * 0.74f, tw, 48f ), 32f, Mint(), align: 0, fontId: 1 );
			return;
		}

		// Telemetry widescreen
		var pad = 34f;
		var colW = (w - pad * 3f) * 0.5f;
		var rowH = 148f;
		ApexRuiText.DrawString( painter, $"S&BOX LIVE TELEMETRY // {_prettyMapName}", new Rect( pad, 26f, w - pad * 2f, 64f ), 44f, SboxCyan(), align: 0, fontId: 1 );
		DrawBigMetricTile( painter, new Rect( pad, 108f, colW, rowH ), "PLAYERS ONLINE", snap.PlayerCount.ToString(), Mint() );
		DrawBigMetricTile( painter, new Rect( pad * 2f + colW, 108f, colW, rowH ), "PERFORMANCE", $"{snap.Fps} FPS", SboxCyan() );
		DrawBigMetricTile( painter, new Rect( pad, 282f, colW, rowH ), "SPAWNED PROPS", snap.PropCount.ToString(), SboxBlue( 1f, 1.2f ) );
		DrawBigMetricTile( painter, new Rect( pad * 2f + colW, 282f, colW, rowH ), "SESSION UPTIME", snap.UptimeText, Gold() );
	}

	private static void DrawStatTile( Painter painter, Rect rect, string label, string value, Color accent )
	{
		FillRect( painter, rect, CardBg( 0.90f ) );
		FillRect( painter, new Rect( rect.Left, rect.Top, 7f, rect.Height ), accent );
		ApexRuiText.DrawString( painter, label, new Rect( rect.Left + 22f, rect.Top + 10f, rect.Width - 34f, rect.Height * 0.38f ), 26f, TextMuted(), align: 0, fontId: 1 );
		ApexRuiText.DrawString( painter, value, new Rect( rect.Left + 22f, rect.Top + rect.Height * 0.44f, rect.Width - 34f, rect.Height * 0.48f ), 44f, TextWhite(), align: 0, fontId: 1 );
	}

	private static void DrawBigMetricTile( Painter painter, Rect rect, string label, string value, Color accent )
	{
		FillRect( painter, rect, CardBg( 0.92f ) );
		FillRect( painter, new Rect( rect.Left, rect.Top, rect.Width, 5f ), accent );
		ApexRuiText.DrawString( painter, label, new Rect( rect.Left + 20f, rect.Top + 16f, rect.Width - 40f, 38f ), 28f, TextMuted(), align: 1, fontId: 1 );
		ApexRuiText.DrawString( painter, value, new Rect( rect.Left + 20f, rect.Top + 56f, rect.Width - 40f, rect.Height - 66f ), 74f, accent, align: 1, fontId: 1 );
	}

	private static void FillRect( Painter painter, Rect rect, Color color )
	{
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( color );
		painter.Rect( rect );
	}

	/// <summary>Converts sRGB [0..1] color to true linear space for our RGBA16F HDR render targets.</summary>
	private static Color Srgb( float r, float g, float b, float a = 1f, float boost = 1f )
	{
		static float Decode( float c ) => c <= 0.04045f ? MathF.Max( c, 0f ) / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
		return new Color( Decode( r ) * boost, Decode( g ) * boost, Decode( b ) * boost, Math.Clamp( a, 0f, 1f ) );
	}

	private static float SmoothStep( float t ) => t * t * (3f - 2f * t);

	private static ApexLegendId ResolveLocalLegend()
	{
		try { return ApexLegendController.LocalActiveLegend; }
		catch { return ApexLegendId.Wraith; }
	}

	private string ResolveLocalWeaponName()
	{
		try
		{
			if ( Scene is null ) return "SANDBOX";
			var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
			var wep = player?.Components.GetAll<BaseCombatWeapon>( FindMode.EverythingInSelfAndDescendants ).FirstOrDefault( w => w.IsActive );
			if ( wep is ApexFirearm af && !string.IsNullOrWhiteSpace( af.GameObject?.Name ) )
				return CleanWeaponLabel( af.GameObject.Name );
			if ( wep is not null && !string.IsNullOrWhiteSpace( wep.GameObject?.Name ) )
				return CleanWeaponLabel( wep.GameObject.Name );
		}
		catch { }
		return "SANDBOX";
	}

	private static string CleanWeaponLabel( string raw )
	{
		var s = raw.Trim();
		if ( s.StartsWith( "mp_weapon_", StringComparison.OrdinalIgnoreCase ) ) s = s["mp_weapon_".Length..];
		else if ( s.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase ) ) s = s["weapon_".Length..];
		else if ( s.StartsWith( "r5_", StringComparison.OrdinalIgnoreCase ) ) s = s["r5_".Length..];
		return s.Replace( '_', ' ' );
	}

	private static string FormatPrettyMapName( string raw )
	{
		if ( string.IsNullOrEmpty( raw ) ) return "APEX ARENA";
		if ( raw.Contains( "canyonlands", StringComparison.OrdinalIgnoreCase ) ) return "KINGS CANYON";
		if ( raw.Contains( "desertlands", StringComparison.OrdinalIgnoreCase ) ) return "WORLD'S EDGE";
		if ( raw.Contains( "olympus", StringComparison.OrdinalIgnoreCase ) ) return "OLYMPUS";
		if ( raw.Contains( "tropic_island", StringComparison.OrdinalIgnoreCase ) ) return "STORM POINT";
		if ( raw.Contains( "divided_moon", StringComparison.OrdinalIgnoreCase ) ) return "BROKEN MOON";
		if ( raw.Contains( "district", StringComparison.OrdinalIgnoreCase ) ) return "E-DISTRICT";
		if ( raw.Contains( "thunderdome", StringComparison.OrdinalIgnoreCase ) ) return "THUNDERDOME";
		if ( raw.Contains( "firingrange", StringComparison.OrdinalIgnoreCase ) ) return "FIRING RANGE";
		return raw.Replace( "mp_rr_", "" ).Replace( '_', ' ' ).ToUpperInvariant();
	}
}

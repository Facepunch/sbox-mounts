using System;
using System.Collections.Concurrent;

namespace Respawn.R5;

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
/// <c>beacon_small_screen_02_off</c>, <c>path_tt_screen_01_off</c>) with clean s&amp;box Q-menu styled displays.
/// Batches every banner's exact embedded <c>mstudioruimesh_t</c> front &amp; back quads into 4 shared world meshes
/// (Left, Center, Right, Horizontal TV) cycling smoothly across 3 simple slides:
/// 1) Full s&amp;box blue banners with the s&amp;box logo,
/// 2) Players in the lobby,
/// 3) Simple session stats (players, uptime, props, FPS).
/// </summary>
[Title( "Apex World Banner System" ), Category( "Respawn" )]
public sealed class ApexWorldBannerSystem : Component
{
	private enum BannerSlot { Left = 0, Center = 1, Right = 2, HorizontalTv = 3 }
	private enum DisplayMode { SboxBrand = 0, LobbyPlayers = 1, SessionStats = 2 }

	private readonly record struct PlayerCardInfo(
		string Name,
		ulong SteamId,
		int PingMs,
		bool IsHost );

	private readonly record struct SessionSnapshot(
		int PlayerCount,
		int PropCount,
		int Fps,
		string UptimeText,
		PlayerCardInfo[] Players );

	private const float ModeDuration = 10f;
	private const float TransitionDuration = 0.65f;
	private const float SurfaceBias = 1.45f;

	private const string FontDisplay = "Poppins";
	private const string FontBody = "Inter";

	[Property] public string MapName { get; set; }

	private readonly SceneModel[] _slotModels = new SceneModel[4];
	private readonly Model[] _builtModels = new Model[4];
	private readonly Texture[] _slotTargets = new Texture[4];
	private readonly Material[] _slotMaterials = new Material[4];
	private readonly bool[] _slotUsed = new bool[4];
	private readonly Dictionary<ulong, Texture> _avatarCache = new();

	private Texture _sboxLogoTex;
	private string _prettyMapName;
	private bool _initialized;

	private float _cycleTime;
	private float _sessionTime;
	private float _smoothedFps = 60f;
	private DisplayMode _lastRenderedMode = (DisplayMode)(-1);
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

		const int ModeCount = 3;
		var totalCycle = ModeDuration * ModeCount;
		var wrapped = _cycleTime % totalCycle;
		var modeIdx = (int)(wrapped / ModeDuration);
		var modeAge = wrapped - modeIdx * ModeDuration;
		var mode = (DisplayMode)Math.Clamp( modeIdx, 0, ModeCount - 1 );
		var prevMode = (DisplayMode)((modeIdx + ModeCount - 1) % ModeCount);
		var inTransition = modeAge < TransitionDuration;

		// Redraw immediately on mode change, at ~24 Hz during the smooth slide transition,
		// and at ~2 Hz while steady so uptime, FPS, props, and players stay live with minimal GPU cost.
		var needsRedraw = mode != _lastRenderedMode
			|| (inTransition && _sinceDraw >= 0.04f)
			|| _sinceDraw >= 0.50f;
		if ( !needsRedraw )
			return;

		_sinceDraw = 0f;
		_lastRenderedMode = mode;

		var snap = CaptureSessionSnapshot();
		var transT = inTransition ? SmoothStep( Math.Clamp( modeAge / TransitionDuration, 0f, 1f ) ) : 1f;
		DrawAllSlots( mode, prevMode, transT, snap );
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
		_sboxLogoTex?.Dispose();
		_sboxLogoTex = null;
		_avatarCache.Clear();
	}

	private static Texture LoadSboxBadgeLinear()
	{
		try
		{
			var raw = ResourceLibrary.Get<DecalDefinition>( "decals/sbox.decal" )?.ColorTexture
				?? Texture.Load( "textures/generated/svgsource/e9a88a831d9379f6.vtex", false );
			if ( raw is not { IsValid: true } )
				return null;

			var src = raw.GetBitmap( 0 );
			int w = src.Width, h = src.Height;
			var badgePixels = new float[w * h * 4];

			static float DecodeSrgb( float c ) => c <= 0.04045f ? MathF.Max( c, 0f ) / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );

			for ( int y = 0; y < h; y++ )
			{
				for ( int x = 0; x < w; x++ )
				{
					var p = src.GetPixel( x, y );
					int idx = (y * w + x) * 4;
					badgePixels[idx + 0] = DecodeSrgb( p.r );
					badgePixels[idx + 1] = DecodeSrgb( p.g );
					badgePixels[idx + 2] = DecodeSrgb( p.b );
					badgePixels[idx + 3] = p.a;
				}
			}

			return Texture.Create( w, h, ImageFormat.RGBA32323232F )
				.WithData( badgePixels )
				.WithName( "r5_sbox_badge_linear" )
				.Finish();
		}
		catch
		{
			return null;
		}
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
		_sboxLogoTex = LoadSboxBadgeLinear();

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

			var mat = Material.Create( $"r5_world_banner_{MapName}_{s}_{Id}", "shaders/respawn/r5_rui.shader" );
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
				.WithName( $"respawn/r5/banners/{MapName}_slot{s}.vmdl" )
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
		_lastRenderedMode = DisplayMode.SboxBrand;
		DrawAllSlots( DisplayMode.SboxBrand, DisplayMode.SessionStats, 1f, CaptureSessionSnapshot() );

		Log.Info( $"Apex Legends {MapName}: activated {_bannerCount} s&box-styled arena banners across {_slotUsed.Count( x => x )} batched display slots" );
		return true;
	}

	private SessionSnapshot CaptureSessionSnapshot()
	{
		var players = new List<PlayerCardInfo>();
		try
		{
			var localId = Connection.Local?.SteamId ?? 0UL;
			foreach ( var conn in Connection.All )
			{
				var name = string.IsNullOrWhiteSpace( conn.DisplayName ) ? "Player" : conn.DisplayName.Trim();
				players.Add( new PlayerCardInfo(
					name,
					conn.SteamId,
					(int)MathF.Round( MathF.Max( 0f, conn.Ping ) ),
					conn.IsHost ) );
			}
			players.Sort( ( a, b ) =>
			{
				var aScore = (a.IsHost ? 2 : 0) + (a.SteamId == localId ? 1 : 0);
				var bScore = (b.IsHost ? 2 : 0) + (b.SteamId == localId ? 1 : 0);
				return bScore.CompareTo( aScore );
			} );
		}
		catch { }

		if ( players.Count == 0 )
		{
			var fallbackName = Connection.Local?.DisplayName;
			if ( string.IsNullOrWhiteSpace( fallbackName ) ) fallbackName = "Player";
			players.Add( new PlayerCardInfo( fallbackName.Trim(), Connection.Local?.SteamId ?? 0UL, 0, true ) );
		}

		var propCount = 0;
		try
		{
			if ( Scene is not null )
				propCount = Scene.GetAllComponents<Prop>().Count();
		}
		catch { }

		var secs = (int)_sessionTime;
		var hrs = secs / 3600;
		var mins = (secs % 3600) / 60;
		var rem = secs % 60;
		var uptime = hrs > 0 ? $"{hrs}:{mins:00}:{rem:00}" : $"{mins:00}:{rem:00}";

		return new SessionSnapshot(
			Math.Max( players.Count, 1 ),
			propCount,
			Math.Clamp( (int)MathF.Round( _smoothedFps ), 1, 999 ),
			uptime,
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

	// Native s&box Q-menu & brand palette (decoded sRGB -> linear for RGBA16F render targets)
	private static Color SboxBrandBlue( float a = 1f ) => Srgb( 50f / 255f, 115f / 255f, 235f / 255f, a );      // #3273EB
	private static Color QCanvasBg( float a = 1f ) => Srgb( 25f / 255f, 30f / 255f, 32f / 255f, a );            // #191E20
	private static Color QCanvasBgDeep( float a = 1f ) => Srgb( 20f / 255f, 24f / 255f, 26f / 255f, a );        // #14181A
	private static Color QSurface( float a = 1f ) => Srgb( 33f / 255f, 39f / 255f, 41f / 255f, a );             // #212729
	private static Color QSurfaceRaised( float a = 1f ) => Srgb( 40f / 255f, 47f / 255f, 50f / 255f, a );       // #282F32
	private static Color QBorder( float a = 1f ) => Srgb( 58f / 255f, 67f / 255f, 70f / 255f, a );              // #3A4346
	private static Color QBluePill( float a = 1f ) => Srgb( 45f / 255f, 93f / 255f, 161f / 255f, a );           // #2D5DA1
	private static Color QBlueTint( float a = 0.16f ) => Srgb( 145f / 255f, 180f / 255f, 255f / 255f, a );      // rgba(145,180,255,0.16)
	private static Color QBlueText( float a = 1f ) => Srgb( 145f / 255f, 180f / 255f, 255f / 255f, a );         // #91B4FF
	private static Color QTextPrimary( float a = 1f ) => Srgb( 242f / 255f, 245f / 255f, 244f / 255f, a );      // #F2F5F4
	private static Color QTextBody( float a = 1f ) => Srgb( 219f / 255f, 225f / 255f, 223f / 255f, a );         // #DBE1DF
	private static Color QTextMuted( float a = 1f ) => Srgb( 150f / 255f, 162f / 255f, 158f / 255f, a );        // #96A29E
	private static Color QOnlineGreen( float a = 1f ) => Srgb( 74f / 255f, 222f / 255f, 128f / 255f, a );       // #4ADE80
	private static Color WhiteAlpha( float a ) => new( 1f, 1f, 1f, Math.Clamp( a, 0f, 1f ) );

	private void DrawAllSlots( DisplayMode mode, DisplayMode prevMode, float transT, SessionSnapshot snap )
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
					DrawSlotContent( painter, slot, prevMode, w, h, snap );
				}
				using ( painter.Scope() )
				{
					painter.Translate( new Vector2( 0f, h * (1f - transT) ) );
					DrawSlotContent( painter, slot, mode, w, h, snap );
				}
			}
			else
			{
				DrawSlotContent( painter, slot, mode, w, h, snap );
			}
		}
	}

	private void DrawSlotContent( Painter painter, BannerSlot slot, DisplayMode mode, float w, float h, SessionSnapshot snap )
	{
		if ( slot == BannerSlot.HorizontalTv )
		{
			DrawHorizontalScreen( painter, mode, w, h, snap );
			return;
		}

		switch ( mode )
		{
			case DisplayMode.SboxBrand:
				DrawVerticalSboxBlue( painter, slot == BannerSlot.Center, w, h );
				break;

			case DisplayMode.LobbyPlayers:
				DrawVerticalLobbyPlayers( painter, slot, w, h, snap );
				break;

			case DisplayMode.SessionStats:
				DrawVerticalSimpleStats( painter, w, h, snap );
				break;
		}
	}

	// =========================================================================
	// SLIDE 1: SOLID S&BOX BLUE BANNER WITH WHITE S&BOX WORDMARK
	// =========================================================================
	private void DrawVerticalSboxBlue( Painter painter, bool showMapName, float w, float h )
	{
		// Clean solid official s&box blue (#3273EB), no logo box or map pill
		FillRoundedRect( painter, new Rect( 0, 0, w, h ), 0f, SboxBrandBlue() );

		var yCenter = showMapName ? h * 0.46f : h * 0.50f;
		DrawText( painter, "s&box", new Rect( 24f, yCenter - 80f, w - 48f, 160f ), FontDisplay, 118f, 800, Color.White, TextFlag.Center );

		if ( showMapName )
			DrawText( painter, _prettyMapName, new Rect( 32f, h * 0.78f, w - 64f, 64f ), FontBody, 32f, 600, WhiteAlpha( 0.90f ), TextFlag.Center );
	}

	// =========================================================================
	// SLIDE 2: PLAYERS IN THE LOBBY (Q-MENU / S&BOX DARK SLATE STYLE)
	// =========================================================================
	private void DrawVerticalLobbyPlayers( Painter painter, BannerSlot slot, float w, float h, SessionSnapshot snap )
	{
		DrawQMenuBackdrop( painter, w, h );

		var pad = 32f;
		var innerW = w - pad * 2f;

		// Top header row: s&box icon + "Players" + green online pill
		var headerY = 48f;
		if ( _sboxLogoTex is { IsValid: true } logo )
			painter.Texture( logo, new Rect( pad, headerY + 4f, 52f, 52f ), Color.White );

		DrawText( painter, "Players", new Rect( pad + 68f, headerY, innerW - 210f, 60f ), FontDisplay, 44f, 700, QTextPrimary(), TextFlag.LeftCenter );

		var countText = $"{snap.PlayerCount} online";
		var pillW = 152f;
		var countPill = new Rect( w - pad - pillW, headerY + 8f, pillW, 44f );
		FillRoundedRect( painter, countPill, 22f, QSurfaceRaised(), QBorder(), 1.5f );
		DrawCircle( painter, new Vector2( countPill.Left + 24f, countPill.Center.y ), 6.5f, QOnlineGreen() );
		DrawText( painter, countText, new Rect( countPill.Left + 38f, countPill.Top, countPill.Width - 46f, countPill.Height ), FontBody, 22f, 600, QTextBody(), TextFlag.LeftCenter );

		// Subtle divider line
		FillRoundedRect( painter, new Rect( pad, headerY + 82f, innerW, 2f ), 1f, QBorder( 0.7f ) );

		// If solo (1 player), show a clean centered rounded player card instead of an empty list
		if ( snap.Players.Length <= 1 )
		{
			var p = snap.Players[0];
			var cardRect = new Rect( pad, headerY + 132f, innerW, 740f );
			FillRoundedRect( painter, cardRect, 28f, QSurface(), QBorder(), 2f );

			var avSz = 260f;
			var avRect = new Rect( (w - avSz) * 0.5f, cardRect.Top + 76f, avSz, avSz );
			DrawRoundedAvatar( painter, avRect, avSz * 0.5f, p );

			var dispName = Truncate( p.Name, 16 );
			DrawText( painter, dispName, new Rect( cardRect.Left + 24f, avRect.Bottom + 42f, cardRect.Width - 48f, 64f ), FontDisplay, 46f, 700, QTextPrimary(), TextFlag.Center );

			var rolePillW = 148f;
			var rolePill = new Rect( (w - rolePillW) * 0.5f, avRect.Bottom + 122f, rolePillW, 46f );
			FillRoundedRect( painter, rolePill, 23f, p.IsHost ? QBluePill() : QBlueTint( 0.18f ) );
			DrawText( painter, p.IsHost ? "Host" : "Player", rolePill, FontBody, 24f, 600, p.IsHost ? Color.White : QBlueText(), TextFlag.Center );

			var pingRect = new Rect( cardRect.Left + 48f, avRect.Bottom + 194f, cardRect.Width - 96f, 44f );
			DrawText( painter, $"{p.PingMs} ms  ·  {_prettyMapName}", pingRect, FontBody, 24f, 500, QTextMuted(), TextFlag.Center );

			DrawQMenuFooter( painter, w, h, "Lobby" );
			return;
		}

		// Multi-player lobby roster: paginate cleanly across Left/Center/Right if >6 players
		const int MaxRows = 6;
		var pageOffset = 0;
		if ( snap.Players.Length > MaxRows )
		{
			pageOffset = slot switch
			{
				BannerSlot.Center => Math.Min( MaxRows, Math.Max( 0, snap.Players.Length - MaxRows ) ),
				BannerSlot.Right => Math.Min( MaxRows * 2, Math.Max( 0, snap.Players.Length - MaxRows ) ),
				_ => 0
			};
		}

		var visibleCount = Math.Min( MaxRows, snap.Players.Length - pageOffset );
		var rowH = visibleCount <= 4 ? 148f : 128f;
		var rowGap = visibleCount <= 4 ? 22f : 18f;
		var y = headerY + 114f;

		for ( var i = 0; i < visibleCount; i++ )
		{
			var p = snap.Players[pageOffset + i];
			var rowRect = new Rect( pad, y, innerW, rowH );
			FillRoundedRect( painter, rowRect, 24f, QSurface(), QBorder(), 1.5f );

			var avSz = rowH > 136f ? 92f : 82f;
			var avRect = new Rect( rowRect.Left + 24f, rowRect.Top + (rowH - avSz) * 0.5f, avSz, avSz );
			DrawRoundedAvatar( painter, avRect, avSz * 0.5f, p );

			var textX = avRect.Right + 22f;
			var textW = rowRect.Right - textX - 24f;
			var nameStr = Truncate( p.Name, 14 );
			DrawText( painter, nameStr, new Rect( textX, rowRect.Top + rowH * 0.18f, textW, 44f ), FontDisplay, 33f, 600, QTextPrimary(), TextFlag.LeftCenter );

			var subY = rowRect.Top + rowH * 0.56f;
			if ( p.IsHost )
			{
				var hostPill = new Rect( textX, subY, 82f, 34f );
				FillRoundedRect( painter, hostPill, 17f, QBluePill() );
				DrawText( painter, "Host", hostPill, FontBody, 19f, 600, Color.White, TextFlag.Center );
				DrawText( painter, $"{p.PingMs} ms", new Rect( hostPill.Right + 14f, subY, textW - 96f, 34f ), FontBody, 22f, 500, QTextMuted(), TextFlag.LeftCenter );
			}
			else
			{
				DrawText( painter, $"{p.PingMs} ms", new Rect( textX, subY, textW, 34f ), FontBody, 22f, 500, QTextMuted(), TextFlag.LeftCenter );
			}

			y += rowH + rowGap;
		}

		var remaining = snap.Players.Length - (pageOffset + visibleCount);
		if ( remaining > 0 )
		{
			var morePill = new Rect( (w - 220f) * 0.5f, y + 12f, 220f, 44f );
			FillRoundedRect( painter, morePill, 22f, QBlueTint( 0.16f ) );
			DrawText( painter, $"+{remaining} more", morePill, FontBody, 22f, 600, QBlueText(), TextFlag.Center );
		}

		DrawQMenuFooter( painter, w, h, _prettyMapName );
	}

	// =========================================================================
	// SLIDE 3: SIMPLE SESSION STATS (Q-MENU / S&BOX DARK SLATE STYLE)
	// =========================================================================
	private void DrawVerticalSimpleStats( Painter painter, float w, float h, SessionSnapshot snap )
	{
		DrawQMenuBackdrop( painter, w, h );

		var pad = 32f;
		var innerW = w - pad * 2f;

		// Header: s&box icon + "Session" + map pill
		var headerY = 48f;
		if ( _sboxLogoTex is { IsValid: true } logo )
			painter.Texture( logo, new Rect( pad, headerY + 4f, 52f, 52f ), Color.White );

		DrawText( painter, "Session", new Rect( pad + 68f, headerY, innerW - 68f, 60f ), FontDisplay, 44f, 700, QTextPrimary(), TextFlag.LeftCenter );

		// Soft rounded map pill (exact .aq-nav-header tint & text color)
		var mapPill = new Rect( pad, headerY + 78f, innerW, 54f );
		FillRoundedRect( painter, mapPill, 16f, QBlueTint( 0.16f ) );
		DrawText( painter, _prettyMapName, new Rect( mapPill.Left + 22f, mapPill.Top, mapPill.Width - 44f, mapPill.Height ), FontBody, 24f, 600, QBlueText(), TextFlag.LeftCenter );

		// 4 clean, generous rounded stat cards
		var cardY = mapPill.Bottom + 36f;
		var cardH = 196f;
		var gap = 24f;

		DrawSimpleStatCard( painter, new Rect( pad, cardY, innerW, cardH ), "Players", snap.PlayerCount.ToString(), QOnlineGreen(), hasDot: true );
		cardY += cardH + gap;
		DrawSimpleStatCard( painter, new Rect( pad, cardY, innerW, cardH ), "Uptime", snap.UptimeText, QBlueText(), hasDot: false );
		cardY += cardH + gap;
		DrawSimpleStatCard( painter, new Rect( pad, cardY, innerW, cardH ), "Props", snap.PropCount.ToString(), QTextPrimary(), hasDot: false );
		cardY += cardH + gap;
		DrawSimpleStatCard( painter, new Rect( pad, cardY, innerW, cardH ), "FPS", snap.Fps.ToString(), QTextPrimary(), hasDot: false );

		DrawQMenuFooter( painter, w, h, "s&box Sandbox" );
	}

	// =========================================================================
	// HORIZONTAL TV SCREENS (1024x512)
	// =========================================================================
	private void DrawHorizontalScreen( Painter painter, DisplayMode mode, float w, float h, SessionSnapshot snap )
	{
		if ( mode == DisplayMode.SboxBrand )
		{
			FillRoundedRect( painter, new Rect( 0, 0, w, h ), 0f, SboxBrandBlue() );
			DrawText( painter, "s&box", new Rect( 48f, h * 0.42f - 100f, w - 96f, 200f ), FontDisplay, 164f, 800, Color.White, TextFlag.Center );
			DrawText( painter, _prettyMapName, new Rect( 48f, h * 0.76f, w - 96f, 56f ), FontBody, 30f, 600, WhiteAlpha( 0.90f ), TextFlag.Center );
			return;
		}

		DrawQMenuBackdrop( painter, w, h );
		var pad = 34f;
		var innerW = w - pad * 2f;

		if ( mode == DisplayMode.LobbyPlayers )
		{
			// Header
			if ( _sboxLogoTex is { IsValid: true } logo )
				painter.Texture( logo, new Rect( pad, 28f, 46f, 46f ), Color.White );
			DrawText( painter, "Players", new Rect( pad + 62f, 24f, 360f, 54f ), FontDisplay, 38f, 700, QTextPrimary(), TextFlag.LeftCenter );

			var countPill = new Rect( w - pad - 156f, 30f, 156f, 42f );
			FillRoundedRect( painter, countPill, 21f, QSurfaceRaised(), QBorder(), 1.5f );
			DrawCircle( painter, new Vector2( countPill.Left + 22f, countPill.Center.y ), 6f, QOnlineGreen() );
			DrawText( painter, $"{snap.PlayerCount} online", new Rect( countPill.Left + 36f, countPill.Top, countPill.Width - 44f, countPill.Height ), FontBody, 20f, 600, QTextBody(), TextFlag.LeftCenter );

			// 2-column grid of rounded player cards (up to 6)
			var cols = snap.Players.Length <= 1 ? 1 : 2;
			var cardW = cols == 1 ? innerW : (innerW - 20f) * 0.5f;
			var cardH = snap.Players.Length <= 2 ? 176f : 112f;
			var maxShow = Math.Min( snap.Players.Length, 6 );
			var startY = 104f;

			for ( var i = 0; i < maxShow; i++ )
			{
				var p = snap.Players[i];
				var col = i % cols;
				var row = i / cols;
				var r = new Rect( pad + col * (cardW + 20f), startY + row * (cardH + 16f), cardW, cardH );
				FillRoundedRect( painter, r, 22f, QSurface(), QBorder(), 1.5f );

				var avSz = cardH > 140f ? 112f : 74f;
				var avRect = new Rect( r.Left + 22f, r.Top + (cardH - avSz) * 0.5f, avSz, avSz );
				DrawRoundedAvatar( painter, avRect, avSz * 0.5f, p );

				var tx = avRect.Right + 22f;
				var tw = r.Right - tx - 22f;
				DrawText( painter, Truncate( p.Name, 18 ), new Rect( tx, r.Top + cardH * 0.20f, tw, 44f ), FontDisplay, cardH > 140f ? 38f : 28f, 600, QTextPrimary(), TextFlag.LeftCenter );

				var subY = r.Top + cardH * 0.56f;
				if ( p.IsHost )
				{
					var hp = new Rect( tx, subY, 76f, 32f );
					FillRoundedRect( painter, hp, 16f, QBluePill() );
					DrawText( painter, "Host", hp, FontBody, 18f, 600, Color.White, TextFlag.Center );
					DrawText( painter, $"{p.PingMs} ms", new Rect( hp.Right + 12f, subY, tw - 88f, 32f ), FontBody, 20f, 500, QTextMuted(), TextFlag.LeftCenter );
				}
				else
				{
					DrawText( painter, $"{p.PingMs} ms", new Rect( tx, subY, tw, 32f ), FontBody, 20f, 500, QTextMuted(), TextFlag.LeftCenter );
				}
			}
			return;
		}

		// Simple Stats widescreen (2x2 clean rounded cards)
		if ( _sboxLogoTex is { IsValid: true } sLogo )
			painter.Texture( sLogo, new Rect( pad, 28f, 46f, 46f ), Color.White );
		DrawText( painter, "Session", new Rect( pad + 62f, 24f, 300f, 54f ), FontDisplay, 38f, 700, QTextPrimary(), TextFlag.LeftCenter );

		var mPillW = MathF.Min( 320f, MathF.Max( 160f, _prettyMapName.Length * 16f + 48f ) );
		var mPill = new Rect( w - pad - mPillW, 30f, mPillW, 42f );
		FillRoundedRect( painter, mPill, 21f, QBlueTint( 0.16f ) );
		DrawText( painter, _prettyMapName, mPill, FontBody, 20f, 600, QBlueText(), TextFlag.Center );

		var colW = (innerW - 20f) * 0.5f;
		var rowH = 176f;
		DrawSimpleStatCard( painter, new Rect( pad, 102f, colW, rowH ), "Players", snap.PlayerCount.ToString(), QOnlineGreen(), hasDot: true );
		DrawSimpleStatCard( painter, new Rect( pad + colW + 20f, 102f, colW, rowH ), "Uptime", snap.UptimeText, QBlueText(), hasDot: false );
		DrawSimpleStatCard( painter, new Rect( pad, 298f, colW, rowH ), "Props", snap.PropCount.ToString(), QTextPrimary(), hasDot: false );
		DrawSimpleStatCard( painter, new Rect( pad + colW + 20f, 298f, colW, rowH ), "FPS", snap.Fps.ToString(), QTextPrimary(), hasDot: false );
	}

	// =========================================================================
	// CLEAN Q-MENU DRAWING PRIMITIVES
	// =========================================================================
	private static void DrawQMenuBackdrop( Painter painter, float w, float h )
	{
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.LinearGradient( QCanvasBg(), QCanvasBgDeep(), 180f );
		painter.Rect( new Rect( 0, 0, w, h ) );
	}

	private static void DrawQMenuFooter( Painter painter, float w, float h, string label )
	{
		var footerRect = new Rect( 32f, h - 78f, w - 64f, 44f );
		DrawText( painter, label, footerRect, FontBody, 22f, 500, QTextMuted( 0.85f ), TextFlag.Center );
	}

	private static void DrawSimpleStatCard( Painter painter, Rect rect, string label, string value, Color valueColor, bool hasDot )
	{
		FillRoundedRect( painter, rect, 24f, QSurface(), QBorder(), 1.5f );

		var labelX = rect.Left + 30f;
		var labelY = rect.Top + 26f;
		if ( hasDot )
		{
			DrawCircle( painter, new Vector2( labelX + 7f, labelY + 17f ), 7f, valueColor );
			labelX += 24f;
		}
		DrawText( painter, label, new Rect( labelX, labelY, rect.Width - 60f, 34f ), FontBody, 25f, 600, QTextMuted(), TextFlag.LeftCenter );
		DrawText( painter, value, new Rect( rect.Left + 30f, rect.Top + rect.Height * 0.36f, rect.Width - 60f, rect.Height * 0.54f ), FontDisplay, 72f, 700, valueColor, TextFlag.LeftCenter );
	}

	private void DrawRoundedAvatar( Painter painter, Rect rect, float radius, PlayerCardInfo p )
	{
		// Soft circular border ring
		FillRoundedRect( painter, rect.Grow( 3f ), radius + 3f, QBorder() );
		FillRoundedRect( painter, rect, radius, QBluePill() );

		var avatar = GetPlayerAvatar( p.SteamId );
		if ( avatar is { IsValid: true } )
		{
			using ( painter.Scope() )
			{
				painter.Clip( rect, radius );
				painter.Texture( avatar, rect, Color.White );
			}
		}
		else
		{
			var initial = string.IsNullOrWhiteSpace( p.Name ) ? "P" : p.Name.Trim()[..1].ToUpperInvariant();
			DrawText( painter, initial, rect, FontDisplay, rect.Width * 0.44f, 700, Color.White, TextFlag.Center );
		}
	}

	private static void FillRoundedRect( Painter painter, Rect rect, float radius, Color fill, Color? borderColor = null, float borderWidth = 0f )
	{
		painter.Fill = Fill.Solid( fill );
		painter.Stroke = borderColor.HasValue && borderWidth > 0f
			? Stroke.Solid( borderColor.Value, borderWidth )
			: Stroke.None;
		if ( radius > 0f )
			painter.Rect( rect, radius );
		else
			painter.Rect( rect );
	}

	private static void DrawCircle( Painter painter, Vector2 center, float radius, Color color )
	{
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( color );
		painter.Circle( center, radius );
	}

	private static void DrawText( Painter painter, string text, Rect rect, string font, float size, int weight, Color color, TextFlag align )
	{
		if ( string.IsNullOrEmpty( text ) )
			return;
		// Poppins/Inter line metrics need ~1.85x font size vertically so Painter.Text never clips/drops lines.
		var minH = size * 1.95f;
		if ( rect.Height < minH )
			rect = new Rect( rect.Left, rect.Center.y - minH * 0.5f, rect.Width, minH );
		painter.TextStyle = TextStyle.Default
			.WithFont( font, size, weight )
			.WithColor( color )
			.WithAlignment( align | TextFlag.DontClip );
		painter.Text( text, rect );
	}

	/// <summary>Converts sRGB [0..1] color to linear space for RGBA16F HDR render targets.</summary>
	private static Color Srgb( float r, float g, float b, float a = 1f )
	{
		static float Decode( float c ) => c <= 0.04045f ? MathF.Max( c, 0f ) / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
		return new Color( Decode( r ), Decode( g ), Decode( b ), Math.Clamp( a, 0f, 1f ) );
	}

	private static float SmoothStep( float t ) => t * t * (3f - 2f * t);

	private static string Truncate( string s, int maxLen )
	{
		if ( string.IsNullOrEmpty( s ) ) return "Player";
		return s.Length <= maxLen ? s : s[..(maxLen - 1)] + "…";
	}

	private static string FormatPrettyMapName( string raw )
	{
		if ( string.IsNullOrEmpty( raw ) ) return "Apex Arena";
		if ( raw.Contains( "canyonlands_staging", StringComparison.OrdinalIgnoreCase ) || raw.Contains( "firingrange", StringComparison.OrdinalIgnoreCase ) ) return "Firing Range";
		if ( raw.Contains( "canyonlands", StringComparison.OrdinalIgnoreCase ) ) return "Kings Canyon";
		if ( raw.Contains( "desertlands", StringComparison.OrdinalIgnoreCase ) ) return "World's Edge";
		if ( raw.Contains( "olympus", StringComparison.OrdinalIgnoreCase ) ) return "Olympus";
		if ( raw.Contains( "tropic_island", StringComparison.OrdinalIgnoreCase ) ) return "Storm Point";
		if ( raw.Contains( "divided_moon", StringComparison.OrdinalIgnoreCase ) ) return "Broken Moon";
		if ( raw.Contains( "district", StringComparison.OrdinalIgnoreCase ) ) return "E-District";
		if ( raw.Contains( "thunderdome", StringComparison.OrdinalIgnoreCase ) ) return "Thunderdome";
		return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase( raw.Replace( "mp_rr_", "" ).Replace( '_', ' ' ) );
	}

	/// <summary>
	/// Renders a live preview texture of any banner slide &amp; slot using the exact in-game Painter pipeline.
	/// </summary>
	internal Texture RenderPreview( int modeIndex, int slotIndex, string mapName, string[] playerNames )
	{
		if ( _sboxLogoTex is not { IsValid: true } )
			_sboxLogoTex = LoadSboxBadgeLinear();
		_prettyMapName = FormatPrettyMapName( mapName );

		var slot = (BannerSlot)Math.Clamp( slotIndex, 0, 3 );
		var mode = (DisplayMode)Math.Clamp( modeIndex, 0, 2 );
		var isTv = slot == BannerSlot.HorizontalTv;
		var rt = Texture.CreateRenderTarget()
			.WithSize( isTv ? 1024 : 512, isTv ? 512 : 1280 )
			.WithFormat( ImageFormat.RGBA16161616F )
			.Create( $"r5_banner_preview_{modeIndex}_{slotIndex}" );

		var cards = new PlayerCardInfo[Math.Max( 1, playerNames?.Length ?? 0 )];
		for ( var i = 0; i < cards.Length; i++ )
		{
			var nm = playerNames is not null && i < playerNames.Length ? playerNames[i] : "zee_x64";
			cards[i] = new PlayerCardInfo( nm, 0UL, i == 0 ? 0 : 18 + i * 9, i == 0 );
		}
		var snap = new SessionSnapshot( cards.Length, 42, 120, "12:34", cards );

		using ( var painter = Painter.Begin( rt ) )
		{
			painter.Clear( Color.Transparent );
			DrawSlotContent( painter, slot, mode, rt.Width, rt.Height, snap );
		}
		return rt;
	}
}

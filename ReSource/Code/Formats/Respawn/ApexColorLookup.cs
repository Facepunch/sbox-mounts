using System;
using System.Buffers.Binary;
using System.IO;

namespace Respawn;

/// <summary>
/// Decodes Apex Legends 33×33×33 ST.2084 PQ HDR color-correction LUTs (<c>materials/correction/*.raw_hdr</c>,
/// version 2, <c>R10G10B10A2</c>) and resamples them into s&amp;box's native 16³ (<c>256×16 RGBA32323232F</c>)
/// post-ACES <see cref="ColorGrading"/> lookup texture.
/// </summary>
internal static class ApexColorLookup
{
	private const int HdrSize = 33;
	private const int HdrTexels = HdrSize * HdrSize * HdrSize;
	private const int HdrByteLength = 4 + HdrTexels * 4; // 143,752 bytes
	private const int LegacySize = 32;
	private const int LegacyByteLength = LegacySize * LegacySize * LegacySize * 3; // 98,304 bytes
	private const int NativeSize = 16;
	private const float ReferenceWhiteNits = 100f;

	// ST.2084 PQ constants (0..10,000 nits)
	private const float PqM1 = 2610f / 16384f;
	private const float PqM2 = 2523f / 32f;
	private const float PqC1 = 3424f / 4096f;
	private const float PqC2 = 2413f / 128f;
	private const float PqC3 = 2392f / 128f;

	public static Texture LoadFromStream( string name, Stream stream )
	{
		using var ms = new MemoryStream();
		stream.CopyTo( ms );
		var bytes = ms.ToArray();

		if ( bytes.Length == HdrByteLength && BinaryPrimitives.ReadUInt32LittleEndian( bytes ) == 2 )
			return BuildHdrTexture( name, bytes.AsSpan( 4 ) );

		if ( bytes.Length == LegacyByteLength )
			return BuildLegacyTexture( name, bytes );

		return null;
	}

	private static Texture BuildHdrTexture( string name, ReadOnlySpan<byte> data )
	{
		var table = new uint[HdrTexels];
		for ( var i = 0; i < HdrTexels; i++ )
			table[i] = BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( i * 4, 4 ) );

		var pixels = new float[NativeSize * NativeSize * NativeSize * 4];
		for ( var b = 0; b < NativeSize; b++ )
			for ( var g = 0; g < NativeSize; g++ )
				for ( var r = 0; r < NativeSize; r++ )
				{
					var input = new Vector3( r, g, b ) / (NativeSize - 1);
					var hdr = AcesInverse( input );
					var pqIn = new Vector3(
						LinearNitsToPq( hdr.x * ReferenceWhiteNits ),
						LinearNitsToPq( hdr.y * ReferenceWhiteNits ),
						LinearNitsToPq( hdr.z * ReferenceWhiteNits ) );
					var pqOut = SampleHdr3D( table, pqIn );
					var hdrOut = new Vector3(
						PqToLinearNits( pqOut.x ) / ReferenceWhiteNits,
						PqToLinearNits( pqOut.y ) / ReferenceWhiteNits,
						PqToLinearNits( pqOut.z ) / ReferenceWhiteNits );

					// Compute gamut-safe residual against AcesForward(hdr) so in-gamut pixels match
					// ACES(PQ^-1(LUT(PQ(hdr)))) exactly while out-of-gamut LUT corners stay smooth.
					var graded = AcesForward( hdrOut );
					var baseline = AcesForward( hdr );
					var output = (input + (graded - baseline)).Clamp( 0f, 1f );

					var offset = (b * NativeSize + r + g * NativeSize * NativeSize) * 4;
					pixels[offset] = output.x;
					pixels[offset + 1] = output.y;
					pixels[offset + 2] = output.z;
					pixels[offset + 3] = 1f;
				}

		return CreateNativeTexture( name, pixels );
	}

	private static Texture BuildLegacyTexture( string name, byte[] data )
	{
		var pixels = new float[NativeSize * NativeSize * NativeSize * 4];
		for ( var b = 0; b < NativeSize; b++ )
			for ( var g = 0; g < NativeSize; g++ )
				for ( var r = 0; r < NativeSize; r++ )
				{
					var input = new Vector3( r, g, b ) / (NativeSize - 1);
					var srgbIn = new Vector3( LinearToSrgb( input.x ), LinearToSrgb( input.y ), LinearToSrgb( input.z ) );
					var srgbOut = SampleLegacy3D( data, srgbIn );
					var offset = (b * NativeSize + r + g * NativeSize * NativeSize) * 4;
					pixels[offset] = SrgbToLinear( srgbOut.x );
					pixels[offset + 1] = SrgbToLinear( srgbOut.y );
					pixels[offset + 2] = SrgbToLinear( srgbOut.z );
					pixels[offset + 3] = 1f;
				}

		return CreateNativeTexture( name, pixels );
	}

	private static Texture CreateNativeTexture( string name, float[] pixels ) => new Texture2DBuilder()
		.WithName( name )
		.WithAnonymous( false )
		.WithSize( NativeSize * NativeSize, NativeSize )
		.WithFormat( ImageFormat.RGBA32323232F )
		.WithData<float>( pixels.AsSpan() )
		.WithStaticUsage()
		.Finish();

	private static Vector3 SampleHdr3D( uint[] table, Vector3 uvw )
	{
		var p = uvw.Clamp( 0f, 1f ) * (HdrSize - 1);
		var x0 = Math.Min( (int)p.x, HdrSize - 2 );
		var y0 = Math.Min( (int)p.y, HdrSize - 2 );
		var z0 = Math.Min( (int)p.z, HdrSize - 2 );
		var fx = p.x - x0;
		var fy = p.y - y0;
		var fz = p.z - z0;

		static Vector3 Read( uint[] t, int x, int y, int z )
		{
			var v = t[x + y * HdrSize + z * HdrSize * HdrSize];
			return new Vector3(
				(v & 0x3FFu) * (1f / 1023f),
				((v >> 10) & 0x3FFu) * (1f / 1023f),
				((v >> 20) & 0x3FFu) * (1f / 1023f) );
		}

		var c00 = Vector3.Lerp( Read( table, x0, y0, z0 ), Read( table, x0 + 1, y0, z0 ), fx );
		var c10 = Vector3.Lerp( Read( table, x0, y0 + 1, z0 ), Read( table, x0 + 1, y0 + 1, z0 ), fx );
		var c01 = Vector3.Lerp( Read( table, x0, y0, z0 + 1 ), Read( table, x0 + 1, y0, z0 + 1 ), fx );
		var c11 = Vector3.Lerp( Read( table, x0, y0 + 1, z0 + 1 ), Read( table, x0 + 1, y0 + 1, z0 + 1 ), fx );
		return Vector3.Lerp( Vector3.Lerp( c00, c10, fy ), Vector3.Lerp( c01, c11, fy ), fz );
	}

	private static Vector3 SampleLegacy3D( byte[] data, Vector3 uvw )
	{
		var p = uvw.Clamp( 0f, 1f ) * (LegacySize - 1);
		var x0 = Math.Min( (int)p.x, LegacySize - 2 );
		var y0 = Math.Min( (int)p.y, LegacySize - 2 );
		var z0 = Math.Min( (int)p.z, LegacySize - 2 );
		var fx = p.x - x0;
		var fy = p.y - y0;
		var fz = p.z - z0;

		static Vector3 Read( byte[] d, int x, int y, int z )
		{
			var o = (x + y * LegacySize + z * LegacySize * LegacySize) * 3;
			return new Vector3( d[o], d[o + 1], d[o + 2] ) * (1f / 255f);
		}

		var c00 = Vector3.Lerp( Read( data, x0, y0, z0 ), Read( data, x0 + 1, y0, z0 ), fx );
		var c10 = Vector3.Lerp( Read( data, x0, y0 + 1, z0 ), Read( data, x0 + 1, y0 + 1, z0 ), fx );
		var c01 = Vector3.Lerp( Read( data, x0, y0, z0 + 1 ), Read( data, x0 + 1, y0, z0 + 1 ), fx );
		var c11 = Vector3.Lerp( Read( data, x0, y0 + 1, z0 + 1 ), Read( data, x0 + 1, y0 + 1, z0 + 1 ), fx );
		return Vector3.Lerp( Vector3.Lerp( c00, c10, fy ), Vector3.Lerp( c01, c11, fy ), fz );
	}

	private static float LinearNitsToPq( float nits )
	{
		if ( nits <= 0f ) return 0f;
		var y = MathF.Pow( nits * (1f / 10000f), PqM1 );
		return Math.Clamp( MathF.Pow( (PqC1 + PqC2 * y) / (1f + PqC3 * y), PqM2 ), 0f, 1f );
	}

	private static float PqToLinearNits( float pq )
	{
		if ( pq <= 0f ) return 0f;
		var np = MathF.Pow( Math.Clamp( pq, 0f, 1f ), 1f / PqM2 );
		var num = MathF.Max( np - PqC1, 0f );
		var den = MathF.Max( PqC2 - PqC3 * np, 1e-6f );
		return MathF.Pow( num / den, 1f / PqM1 ) * 10000f;
	}

	// Exact match of s&box's pp_uber.shader ToneMapping_Aces (row-vector * matrix).
	private static Vector3 AcesForward( Vector3 c )
	{
		var vx = c.x * 0.59719f + c.y * 0.35458f + c.z * 0.04823f;
		var vy = c.x * 0.07600f + c.y * 0.90834f + c.z * 0.01566f;
		var vz = c.x * 0.02840f + c.y * 0.13383f + c.z * 0.83777f;

		static float Curve( float x ) =>
			(x * (x + 0.0245786f) - 0.000090537f) / (x * (0.983729f * x + 0.4329510f) + 0.238081f);

		var ax = Curve( vx );
		var ay = Curve( vy );
		var az = Curve( vz );

		return new Vector3(
			ax * 1.60475f - ay * 0.53108f - az * 0.07367f,
			-ax * 0.10208f + ay * 1.10813f - az * 0.00605f,
			-ax * 0.00327f - ay * 0.07276f + az * 1.07602f ).Clamp( 0f, 1f );
	}

	private static Vector3 AcesInverse( Vector3 c )
	{
		// Exact inverse of m2 (row-vector * m2^-1)
		var yx = c.x * 0.64303825f + c.y * 0.31118675f + c.z * 0.04577546f;
		var yy = c.x * 0.05926869f + c.y * 0.93143649f + c.z * 0.00929492f;
		var yz = c.x * 0.00596190f + c.y * 0.06392902f + c.z * 0.93011838f;

		static float InvCurve( float y )
		{
			y = Math.Clamp( y, 0f, 0.995f );
			var a = 1f - 0.983729f * y;
			var b = 0.0245786f - 0.4329510f * y;
			var k = -0.000090537f - 0.238081f * y;
			var disc = MathF.Max( 0f, b * b - 4f * a * k );
			return MathF.Max( 0f, (-b + MathF.Sqrt( disc )) / (2f * a) );
		}

		var vx = InvCurve( yx );
		var vy = InvCurve( yy );
		var vz = InvCurve( yz );

		// Exact inverse of m1 (row-vector * m1^-1)
		return new Vector3(
			MathF.Max( 0f, vx * 1.76474097f - vy * 0.67577768f - vz * 0.08896329f ),
			MathF.Max( 0f, -vx * 0.14702785f + vy * 1.16025151f - vz * 0.01322366f ),
			MathF.Max( 0f, -vx * 0.03633683f - vy * 0.16243644f + vz * 1.19877327f ) );
	}

	private static float LinearToSrgb( float v ) =>
		v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow( MathF.Max( v, 0f ), 1f / 2.4f ) - 0.055f;

	private static float SrgbToLinear( float v ) =>
		v <= 0.04045f ? v / 12.92f : MathF.Pow( (MathF.Max( v, 0f ) + 0.055f) / 1.055f, 2.4f );
}

/// <summary>
/// Runtime applier for Apex Legends map color-correction LUTs (<c>materials/correction/*.raw_hdr</c>).
/// Stores the LUT path as a serializable property so it survives <see cref="SceneFile"/> serialization
/// without re-entering the mount resource loader lock during map build.
/// </summary>
[Hide]
public sealed class ApexColorGrading : Component
{
	/// <summary>
	/// Controls whether Apex Legends map <c>.raw_hdr</c> color-correction LUTs are applied.
	/// Disabled by default; toggleable live from the Apex Legends settings menu.
	/// </summary>
	public static bool HdrLutsEnabled { get; set; } = false;

	[Property] public string LookupPath { get; set; }
	[Property] public float BlendFactor { get; set; } = 1f;

	private bool _applied;
	private bool _appliedEnabled;

	public static void RefreshScene( Scene scene )
	{
		if ( scene is null )
			return;
		foreach ( var c in scene.GetAllComponents<ApexColorGrading>() )
		{
			if ( c.IsValid() )
				c.SyncState();
		}
	}

	protected override void OnEnabled()
	{
		_applied = false;
		SyncState();
	}

	protected override void OnStart()
	{
		if ( !_applied || _appliedEnabled != HdrLutsEnabled )
			SyncState();
	}

	protected override void OnUpdate()
	{
		if ( !_applied || _appliedEnabled != HdrLutsEnabled )
			SyncState();
	}

	private void SyncState()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( LookupPath ) )
			return;

		var wantEnabled = HdrLutsEnabled;
		if ( !wantEnabled )
		{
			var existing = Components.Get<ColorGrading>( FindMode.EverythingInSelf );
			if ( existing.IsValid() )
				existing.Enabled = false;
			_applied = true;
			_appliedEnabled = false;
			return;
		}

		var mount = Sandbox.Mounting.Directory.Get( "r5" ) as R5.ApexMount;
		var lut = mount?.Assets?.LoadColorLookup( LookupPath );
		if ( lut is null || !lut.IsValid )
			return;

		var grading = Components.GetOrCreate<ColorGrading>();
		grading.GradingMethod = ColorGrading.GradingType.LUT;
		grading.ColorSpace = ColorGrading.ColorSpaceEnum.None;
		grading.LookupTexture = lut;
		grading.BlendFactor = Math.Clamp( BlendFactor, 0f, 1f );
		grading.Enabled = true;
		_applied = true;
		_appliedEnabled = true;
	}
}

/// <summary>
/// Serializable local wind volume (<c>wind_volume</c> / <c>wind_volume_brush</c>) evaluated at runtime by
/// <see cref="ApexMapEnvironment"/> to modulate foliage and banner wind locally across outdoor/indoor regions.
/// </summary>
public sealed class ApexWindVolumeData
{
	public Vector3 Origin { get; set; }
	public BBox LocalBounds { get; set; }
	public Vector2 WindDir { get; set; }
	public float WindSpeed { get; set; } = 1f;
	public int Priority { get; set; }
}

/// <summary>
/// Runtime applier for global Apex Legends map environment render attributes: directional sun cloud-mask
/// projection (<c>light_environment.cloudmask</c> + <c>cloudoffset</c>) and authored map wind vector
/// (<c>wind_volume</c> / <c>wind_volume_brush</c>). Persists cleanly across <see cref="SceneFile"/> serialization and clears on disable.
/// </summary>
[Hide]
public sealed class ApexMapEnvironment : Component
{
	[Property] public string MapName { get; set; }
	[Property] public string CloudMaskPath { get; set; }
	[Property] public Vector4 CloudMaskRowU { get; set; }
	[Property] public Vector4 CloudMaskRowV { get; set; }
	[Property] public float CloudMaskStrength { get; set; } = 1f;
	[Property] public Vector4 WindGlobal { get; set; }
	[Property] public List<ApexWindVolumeData> WindVolumes { get; set; } = [];

	private bool _applied;
	private Vector4 _currentWind;
	private Vector4 _targetWind;
	private TimeSince _sinceWindEval = 10f;

	protected override void OnEnabled()
	{
		_applied = false;
		_currentWind = WindGlobal;
		_targetWind = WindGlobal;
		Apply();
	}

	protected override void OnStart()
	{
		if ( !_applied )
			Apply();
	}

	protected override void OnUpdate()
	{
		if ( !_applied )
			Apply();

		if ( Application.IsDedicatedServer || Scene?.RenderAttributes is not { } attrs )
			return;
		if ( WindVolumes is not { Count: > 0 } )
			return;

		if ( _sinceWindEval >= 0.15f )
		{
			_sinceWindEval = 0;
			var camPos = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
			ApexWindVolumeData best = null;
			var bestPrio = int.MinValue;
			var bestVol = float.MaxValue;
			for ( var i = 0; i < WindVolumes.Count; i++ )
			{
				var wv = WindVolumes[i];
				var local = camPos - wv.Origin;
				if ( local.x < wv.LocalBounds.Mins.x || local.x > wv.LocalBounds.Maxs.x
					|| local.y < wv.LocalBounds.Mins.y || local.y > wv.LocalBounds.Maxs.y
					|| local.z < wv.LocalBounds.Mins.z || local.z > wv.LocalBounds.Maxs.z )
					continue;
				var vol = wv.LocalBounds.Volume;
				if ( wv.Priority > bestPrio || (wv.Priority == bestPrio && vol < bestVol) )
				{
					best = wv;
					bestPrio = wv.Priority;
					bestVol = vol;
				}
			}
			_targetWind = best is not null
				? new Vector4( best.WindDir.x, best.WindDir.y, best.WindSpeed, 1f )
				: WindGlobal;
		}

		if ( _targetWind.w > 0.5f )
		{
			if ( _currentWind.w < 0.5f ) _currentWind = _targetWind;
			else _currentWind = Vector4.Lerp( _currentWind, _targetWind, Math.Clamp( Time.Delta * 2.5f, 0f, 1f ) );
			attrs.Set( "R5WindGlobal", _currentWind );
		}
	}

	protected override void OnDisabled() => Clear();
	protected override void OnDestroy() => Clear();

	private void Apply()
	{
		if ( Application.IsDedicatedServer || Scene is null )
			return;
		var attrs = Scene.RenderAttributes;
		if ( attrs is null )
			return;

		if ( WindGlobal.w > 0.5f )
			attrs.Set( "R5WindGlobal", WindGlobal );

		if ( string.IsNullOrWhiteSpace( CloudMaskPath ) )
		{
			attrs.Set( "R5CloudMaskParams", Vector4.Zero );
			_applied = true;
			return;
		}

		var mount = Sandbox.Mounting.Directory.Get( "r5" ) as R5.ApexMount;
		var assets = mount?.Assets;
		if ( assets is null )
			return;

		var tex = assets.LoadCloudMaskTexture( CloudMaskPath );
		if ( tex is null && !string.IsNullOrWhiteSpace( MapName ) )
		{
			assets.EnsureMapLoaded( MapName );
			tex = assets.LoadCloudMaskTexture( CloudMaskPath );
		}
		if ( tex is null || !tex.IsValid )
			return;

		attrs.Set( "R5CloudMask", tex );
		attrs.Set( "R5CloudMaskRowU", CloudMaskRowU );
		attrs.Set( "R5CloudMaskRowV", CloudMaskRowV );
		attrs.Set( "R5CloudMaskParams", new Vector4( 1f, Math.Clamp( CloudMaskStrength, 0f, 1f ), 0f, 0f ) );
		_applied = true;
	}

	private void Clear()
	{
		if ( Scene?.RenderAttributes is not { } attrs )
			return;
		attrs.Set( "R5CloudMaskParams", Vector4.Zero );
		attrs.Set( "R5WindGlobal", Vector4.Zero );
		_applied = false;
	}
}

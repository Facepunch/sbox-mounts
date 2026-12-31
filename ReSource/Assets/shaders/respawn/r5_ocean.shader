// Apex Legends (R5) Dynamic Ocean Water Simulation Shader (r5_ocean.shader).
// Renders BSP dynamic water bodies (Lumps 44-48) with multi-octave Gerstner swells,
// coastal wave-volume shoreline rollers, Beer-Lambert tropical depth absorption,
// subsurface crest scattering, dual-layer normal ripples, animated shoreline foam, and caustics.
import sbox.surface.v1;

#include "sbox/engine.slangh"

public struct R5OceanVaryings
{
	public float4 WaveData : TEXCOORD4; // xy: map water-mask UV, z: crest foam factor, w: wave height
	public float4 Color : COLOR0;       // b: outer perimeter Euclidean edge distance (0 at rim -> 1 inward)
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color )]
public struct R5Ocean : ISurface
{
	typealias Varyings = R5OceanVaryings;

	[Srgb] Texture2D WaterScatter;
	[Srgb( false )] Texture2D WaterMask;
	[Srgb( false )] Texture2D WaveDisplace;
	[Srgb] Texture2D WaveAlbedo;
	[Srgb( false )] Texture2D WaveNormal;
	[Srgb] Texture2D FoamAlbedo;
	[Srgb( false )] Texture2D FoamNormal;
	[Srgb( false )] Texture2D FoamHeight;
	[Srgb] Texture2D DetailColor;
	[Srgb( false )] Texture2D DetailNormal;
	[Srgb( false )] Texture2D Caustics;
	[Srgb( false )] Texture2D WaveParam;

	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState MaskSampler;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState WaterSampler;

	[Feature, Blend( BlendMode.Premultiplied )] bool Translucent;
	[Feature, TwoSided] bool DoubleSided;

	// xy: c_waterMaskWorldMin, z: c_waterMaskWorldExtentReciprocal, w: waterHeight
	float4 WaterMaskBounds = float4( -62464.0, -62464.0, 0.0000080046, -8.0 );
	// x: waveSpeed (200), y: waveScale (0.0005), z: swellAmplitude (1.0), w: simSpeed (2.0)
	float4 OceanWaveParams = float4( 200.0, 0.0005, 1.0, 2.0 );
	float3 DeepWaterColor = float3( 0.016, 0.068, 0.110 );
	float3 ShallowWaterColor = float3( 0.018, 0.155, 0.215 );
	float3 ScatterTint = float3( 0.020, 0.195, 0.255 );
	bool FogEnabled = true;

	// Scene-global Apex map cloud-mask sun shadow projection (bound via Scene.RenderAttributes)
	[Attribute( "R5CloudMask" ), Srgb] Texture2D g_tR5CloudMask;
	[Attribute( "R5CloudMaskRowU" )] float4 g_vR5CloudMaskRowU = float4( 0, 0, 0, 0 );
	[Attribute( "R5CloudMaskRowV" )] float4 g_vR5CloudMaskRowV = float4( 0, 0, 0, 0 );
	[Attribute( "R5CloudMaskParams" )] float4 g_vR5CloudMaskParams = float4( 0, 0, 0, 0 );

	float3 SampleCloudMask( float3 worldPos )
	{
		if ( g_vR5CloudMaskParams.x < 0.5 )
			return float3( 1.0, 1.0, 1.0 );
		float2 uv = float2(
			dot( worldPos, g_vR5CloudMaskRowU.xyz ) + g_vR5CloudMaskRowU.w,
			dot( worldPos, g_vR5CloudMaskRowV.xyz ) + g_vR5CloudMaskRowV.w );
		if ( uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 )
			return float3( 1.0, 1.0, 1.0 );
		float3 cm = g_tR5CloudMask.Sample( MaskSampler, uv ).rgb;
		return lerp( float3( 1.0, 1.0, 1.0 ), cm, saturate( g_vR5CloudMaskParams.y ) );
	}

	float2 WorldToMaskUv( float2 worldXy )
	{
		float2 uv = ( worldXy - WaterMaskBounds.xy ) * WaterMaskBounds.z;
		return float2( saturate( uv.x ), saturate( 1.0 - uv.y ) );
	}

	float2 DecodeBc5Normal( float2 rg )
	{
		return rg * 2.0 - 1.0;
	}

	float2 CombineSlopes( float2 a, float2 b )
	{
		float2 s = a + b;
		float d2 = dot( s, s );
		return d2 > 0.92 ? s * rsqrt( 1.0 + ( d2 - 0.92 ) ) : s;
	}

	// Evaluate one directional Gerstner swell component (pos offset + partial slope + steepness crest).
	void EvalGerstner( float2 p, float t, float2 dir, float wavelength, float amplitude, float steepness, float speedScale,
		inout float3 disp, inout float2 slope, inout float crest )
	{
		float k = 6.2831853 / wavelength;
		float c = sqrt( 386.0 / k ) * speedScale;
		float phase = k * dot( dir, p ) - c * t;
		float s = sin( phase );
		float co = cos( phase );
		float qa = steepness * amplitude;
		disp.xy += dir * ( qa * co );
		disp.z += amplitude * s;
		slope += dir * ( k * amplitude * co );
		crest += saturate( s * 0.5 + 0.5 ) * steepness;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		float2 maskUv = WorldToMaskUv( v.Position.xy );
		float4 maskTex = WaterMask.SampleLevel( MaskSampler, maskUv, 0 );
		float openOcean = maskTex.r;
		float bayWater = max( maskTex.g, maskTex.b );
		float4 waveParam = WaveParam.SampleLevel( MaskSampler, maskUv, 0 );

		// Attenuate vertical displacement gently near dry beaches, sheltered inland bays (Fish Farms: R=0, GB=1),
		// calm water_wave_volume zones (waveParam.b), and smoothly to 0 along the outer open-ocean rim.
		float waveVolScale = saturate( waveParam.b );
		float edgeDist = saturate( values.Color.b );
		float outerRimFade = lerp( 1.0, smoothstep( 0.0, 1.0, edgeDist ), smoothstep( 0.22, 0.55, openOcean ) );
		float swellMask = smoothstep( 0.06, 0.38, openOcean ) * OceanWaveParams.z * waveVolScale * outerRimFade;
		float t = v.Time * max( OceanWaveParams.w * 0.45, 0.1 );

		float3 disp = 0;
		float2 slope = 0;
		float crest = 0;

		// Broad predominantly wind-aligned tropical ocean swells (long wavelengths & narrow directional spread
		// so aerial views show natural rolling swells with zero checkerboard interference pattern).
		EvalGerstner( v.Position.xy, t, float2( -0.94, -0.34 ), 4600.0, 4.2 * swellMask, 0.14, 0.72, disp, slope, crest );
		EvalGerstner( v.Position.xy, t, float2( -0.99, -0.10 ), 2900.0, 2.2 * swellMask, 0.13, 0.84, disp, slope, crest );
		EvalGerstner( v.Position.xy, t, float2( -0.82, -0.57 ), 1850.0, 1.1 * swellMask, 0.12, 0.96, disp, slope, crest );

		// Coastal rolling surf waves driven by BSP wave direction volume texture (Lump 48), strictly near open surf beaches.
		float2 rawWaveDir = waveParam.rg * 2.0 - 1.0;
		float rawWaveLen = length( rawWaveDir );
		float hasShoreWave = step( 0.08, waveParam.r + waveParam.g ) * smoothstep( 0.04, 0.18, openOcean ) * ( 1.0 - smoothstep( 0.24, 0.48, openOcean ) ) * ( 1.0 - bayWater * 0.8 );
		if ( hasShoreWave > 0.001 && rawWaveLen > 0.05 )
		{
			float2 sDir = rawWaveDir / rawWaveLen;
			float prog = frac( ( OceanWaveParams.x * v.Time - dot( sDir, v.Position.xy ) ) * OceanWaveParams.y - 0.5 );
			float surfWave = sin( prog * 6.2831853 );
			float surfPeak = pow( saturate( surfWave * 0.5 + 0.5 ), 2.6 );
			float surfAmp = 2.6 * hasShoreWave * OceanWaveParams.z * waveVolScale * outerRimFade;
			disp.z += surfWave * surfAmp;
			disp.xy += sDir * ( cos( prog * 6.2831853 ) * surfAmp * 0.45 );
			slope += sDir * ( cos( prog * 6.2831853 ) * surfAmp * OceanWaveParams.y * 6.2831853 );
			crest += surfPeak * hasShoreWave * 0.65;
		}

		v.Position += disp;
		float3 n = normalize( float3( -slope.x, -slope.y, 1.0 ) );
		v.Normal = n;
		values.WaveData = float4( maskUv, saturate( crest * 0.85 ), disp.z );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Albedo = DeepWaterColor;
		o.Normal = i.Normal;
		o.Roughness = 0.06;
		o.Metalness = 0.0;
		o.AmbientOcclusion = 1.0;
		o.Opacity = 1.0;
		o.Fog = FogEnabled;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		float3 fromCam = i.Position - i.Camera;
		float camDist2 = max( dot( fromCam, fromCam ), 1e-4 );
		float camDist = sqrt( camDist2 );
		float3 viewDir = -fromCam / camDist;

		float2 maskUv = i.Varyings.WaveData.xy;
		float4 maskTex = WaterMask.Sample( MaskSampler, maskUv );
		float4 waveParam = WaveParam.Sample( MaskSampler, maskUv );
		// WaterMask encodes R = open ocean, G/B = sheltered coastal bays & lagoons (Fish Farms, North Cove).
		float openOcean = maskTex.r;
		float bayWater = max( maskTex.g, maskTex.b );
		float anyWater = max( openOcean, bayWater );

		// True hardware vertical water depth near coastlines & bays; offshore blend smoothly to mask-derived depth
		// so the outer vista ocean sheet sitting right below Z=-8 never tricks deep ocean into reading as 10u shallow!
		float maskDepth = lerp( lerp( 18.0, 140.0, bayWater ), 900.0, openOcean * openOcean );
		float waterDepth = maskDepth;
		float sceneLinear = Depth::GetLinear( i.ScreenPosition.xy );
		float pixelLinear = Depth::Linearize( i.ScreenPosition.z );
		if ( sceneLinear > 0.01 && pixelLinear > 0.01 && sceneLinear < 120000.0 )
		{
			float depthDiff = max( sceneLinear - pixelLinear, 0.0 );
			float rayZ = max( abs( viewDir.z ), 0.14 );
			float verticalDepth = depthDiff * rayZ;
			float distTrust = ( 1.0 - smoothstep( 12000.0, 32000.0, camDist ) ) * ( 1.0 - smoothstep( 0.22, 0.55, openOcean ) );
			waterDepth = lerp( maskDepth, verticalDepth, distTrust );
			waterDepth = max( waterDepth, maskDepth * smoothstep( 0.25, 0.60, openOcean ) );
		}

		// Multi-scale non-repeating animated ripples using Storm Point's seamless DetailNormal rotated across 4 octaves
		// (never tiling WaveNormal, which is a 1D breaking-surf strip and causes visible square tile patches!).
		float t = i.Time;
		float2 wp = i.Position.xy;
		float2 wpRot1 = float2( wp.x * 0.7986 - wp.y * 0.6018, wp.x * 0.6018 + wp.y * 0.7986 ); // +37 deg
		float2 wpRot2 = float2( wp.x * 0.6018 + wp.y * 0.7986, -wp.x * 0.7986 + wp.y * 0.6018 ); // -53 deg
		float2 wpRot3 = float2( wp.x * 0.9336 - wp.y * 0.3584, wp.x * 0.3584 + wp.y * 0.9336 ); // +21 deg
		float2 uvMacroA = wp     * 0.00038 + float2( -0.014, -0.006 ) * t;
		float2 uvMacroB = wpRot1 * 0.00061 + float2(  0.009, -0.013 ) * t;
		float2 uvMidA   = wpRot2 * 0.00135 + float2( -0.024,  0.014 ) * t;
		float2 uvFineA  = wpRot3 * 0.00275 + float2( -0.038,  0.019 ) * t;

		float2 nMacro = CombineSlopes(
			DecodeBc5Normal( DetailNormal.Sample( WaterSampler, uvMacroA ).rg ) * 0.50,
			DecodeBc5Normal( DetailNormal.Sample( WaterSampler, uvMacroB ).rg ) * 0.44 );
		float2 nMid = DecodeBc5Normal( DetailNormal.Sample( WaterSampler, uvMidA ).rg ) * 0.40;
		float2 nFine = DecodeBc5Normal( DetailNormal.Sample( WaterSampler, uvFineA ).rg ) * 0.36;

		// Fade high-frequency ripples smoothly over distance to avoid horizon sparkling/aliasing.
		float midFade = 1.0 - smoothstep( 5000.0, 26000.0, camDist );
		float fineFade = 1.0 - smoothstep( 1600.0, 12000.0, camDist );
		float2 rippleSlope = CombineSlopes( CombineSlopes( nMacro * 0.58, nMid * ( 0.48 * midFade ) ), nFine * ( 0.52 * fineFade ) );

		// Combine analytical Gerstner swell normal with animated surface ripples.
		float3 baseN = normalize( i.Normal );
		float3 waterN = normalize( float3( baseN.x - rippleSlope.x * 0.60, baseN.y - rippleSlope.y * 0.60, max( baseN.z, 0.25 ) ) );

		// Tropical Beer-Lambert depth absorption + authored DetailColor macro variation + WaterScatter subsurface tint.
		float3 detailCol = DetailColor.Sample( WaterSampler, wp * 0.00022 + float2( -0.004, -0.002 ) * t ).rgb;
		float3 scatterTex = WaterScatter.Sample( WaterSampler, float2( saturate( waterDepth / 450.0 ), 0.5 ) ).rgb;

		float shallowFactor = exp( -waterDepth * 0.0075 );
		float deepFactor = 1.0 - exp( -waterDepth * 0.0028 );
		float3 bodyColor = lerp( ShallowWaterColor * lerp( 0.90, 1.12, detailCol.g ), DeepWaterColor * lerp( 0.85, 1.18, detailCol.b ), saturate( deepFactor * 1.15 ) );
		// Subtle open-ocean cerulean/azure variation matching Storm Point's outer vista ocean.
		float macroSwirl = saturate( detailCol.r * 1.8 );
		bodyColor = lerp( bodyColor, bodyColor * float3( 0.78, 1.08, 1.22 ), macroSwirl * 0.28 * ( 1.0 - shallowFactor ) );

		// Underwater sunlight caustics visible in shallow coastal bays & reefs.
		float2 caustUvA = wp * 0.0032 + rippleSlope * 0.08 + float2( 0.03, 0.02 ) * t;
		float2 caustUvB = wp * 0.0046 - rippleSlope * 0.06 + float2( -0.025, 0.035 ) * t;
		float caust = min( Caustics.Sample( WaterSampler, caustUvA ).r, Caustics.Sample( WaterSampler, caustUvB ).r );
		float caustMask = shallowFactor * smoothstep( 1.5, 18.0, waterDepth ) * ( 1.0 - smoothstep( 2500.0, 9000.0, camDist ) );
		bodyColor += scatterTex * float3( 0.08, 0.24, 0.28 ) * ( caust * caustMask * 1.2 );

		// Animated shoreline breaking foam & subtle offshore whitecap flecks using authored Foam textures.
		float2 foamUvA = wp * 0.0036 + rippleSlope * 0.05 + float2( -0.025, -0.015 ) * t;
		float2 foamUvB = wp * 0.0019 - rippleSlope * 0.04 + float2(  0.015, -0.020 ) * t;
		float3 foamAlb = FoamAlbedo.Sample( WaterSampler, foamUvA ).rgb;
		float foamH = FoamHeight.Sample( WaterSampler, foamUvA ).r * 0.65 + FoamHeight.Sample( WaterSampler, foamUvB ).r * 0.35;
		float2 foamN = DecodeBc5Normal( FoamNormal.Sample( WaterSampler, foamUvA ).rg );

		// Shore contact foam band (0..45u depth) + coastal surf wave rollers strictly near open surf beaches.
		float shoreZone = 1.0 - smoothstep( 0.14, 0.42, openOcean );
		float shoreBand = ( 1.0 - smoothstep( 4.0, 48.0, waterDepth ) ) * smoothstep( 0.5, 5.0, waterDepth ) * shoreZone;
		float surfLines = 0.0;
		float2 rawWaveDir = waveParam.rg * 2.0 - 1.0;
		float rawWaveLen = length( rawWaveDir );
		if ( shoreZone > 0.01 && bayWater < 0.35 && ( waveParam.r + waveParam.g ) > 0.08 && rawWaveLen > 0.05 )
		{
			float2 sDir = rawWaveDir / rawWaveLen;
			float prog = frac( ( OceanWaveParams.x * t - dot( sDir, wp ) ) * OceanWaveParams.y - 0.5 );
			float band = exp( -pow( ( prog - 0.5 ) * 6.0, 2.0 ) );
			float surfDepthMask = ( 1.0 - smoothstep( 18.0, 180.0, waterDepth ) ) * smoothstep( 3.0, 20.0, waterDepth ) * shoreZone;
			surfLines = band * surfDepthMask * smoothstep( 0.28, 0.72, foamH ) * 0.65;
		}
		// Subtle wave-crest whitecaps offshore only on steepest peaks.
		float crestFoam = smoothstep( 0.75, 0.98, i.Varyings.WaveData.z ) * smoothstep( 0.25, 0.65, openOcean ) * 0.18;

		float foamRaw = saturate( shoreBand * 1.05 + surfLines + crestFoam );
		float foamMask = smoothstep( saturate( 0.76 - foamRaw * 0.75 ), saturate( 0.94 - foamRaw * 0.62 ), foamH ) * saturate( foamRaw * 1.35 );
		foamMask = max( foamMask, shoreBand * smoothstep( 0.30, 0.75, foamH ) * 0.68 );

		float3 finalN = normalize( lerp( waterN, normalize( float3( waterN.x - foamN.x * 0.35, waterN.y - foamN.y * 0.35, max( waterN.z, 0.3 ) ) ), foamMask ) );
		float3 waveAlb = WaveAlbedo.Sample( WaterSampler, foamUvB ).rgb;
		float3 foamColor = lerp( waveAlb, foamAlb, 0.7 ) * float3( 0.92, 0.97, 0.99 );

		float ndotv = saturate( abs( dot( finalN, viewDir ) ) );
		float fresnel = 0.025 + 0.975 * pow( 1.0 - ndotv, 5.0 );

		o.Albedo = lerp( bodyColor, foamColor, foamMask );
		o.Normal = finalN;
		o.Roughness = lerp( lerp( 0.045, 0.13, saturate( camDist / 28000.0 ) ), 0.62, foamMask );
		o.Metalness = 0.0;
		o.AmbientOcclusion = 1.0;
		o.AmbientOcclusionDirectSpecular = 0.0;

		// Soft beach feathering + physical Beer-Lambert body opacity + Fresnel reflection opacity + seamless outer-rim fade.
		float shoreEdgeFade = smoothstep( 0.0, 14.0, waterDepth );
		float depthOpacity = 1.0 - exp( -waterDepth * 0.011 );
		float waterOpacity = saturate( max( depthOpacity, fresnel * 0.92 ) );
		waterOpacity = max( waterOpacity, foamMask * 0.96 );
		waterOpacity = lerp( waterOpacity, 1.0, smoothstep( 0.45, 0.85, anyWater ) );
		float edgeDist = saturate( i.Varyings.Color.b );
		float outerRimFade = lerp( 1.0, smoothstep( 0.0, 1.0, edgeDist ), smoothstep( 0.22, 0.55, openOcean ) );
		o.Opacity = saturate( waterOpacity * max( shoreEdgeFade, smoothstep( 0.30, 0.70, anyWater ) ) * outerRimFade );

		// Subsurface turquoise glow through raised wave crests.
		float crestScatter = saturate( i.Varyings.WaveData.w * 0.08 + 0.25 ) * ( 1.0 - foamMask ) * ( 1.0 - fresnel ) * saturate( anyWater * 1.5 );
		o.Emission = ScatterTint * scatterTex * ( crestScatter * 0.12 );

		SurfaceLight light = lighting.LightMaterialWithSpecular( o, float3( 0.025, 0.025, 0.025 ) );
		if ( g_vR5CloudMaskParams.x > 0.5 )
		{
			float3 cloudShadow = SampleCloudMask( i.Position );
			light.Diffuse *= cloudShadow;
			light.Specular *= cloudShadow;
		}
		// Modulate indirect sky reflection inside shaded water_envmap_volume regions (waveParam.a: under buildings, docks, covered caves).
		float envMod = saturate( waveParam.a );
		light.IndirectSpecular *= lerp( 0.25, 1.0, envMod );
		float3 color = light.Color( o );

		// Add crisp sky-reflection boost at grazing angles using the scene's baked IBL specular + ambient sky bounce.
		float3 skyReflectFallback = max( light.IndirectDiffuse * float3( 0.75, 0.95, 1.15 ), float3( 0.06, 0.12, 0.18 ) );
		float specLuma = dot( light.IndirectSpecular, float3( 0.2126, 0.7152, 0.0722 ) );
		if ( specLuma < 0.08 )
			color += skyReflectFallback * fresnel * ( 1.0 - foamMask ) * saturate( 1.0 - specLuma * 12.0 ) * ( 0.55 * envMod );

		// Match subtle atmospheric horizon fog (0.22) with the outer skybox ocean so there is zero fog-color cliff at the boundary.
		if ( FogEnabled && lighting.FogEnabled() )
			color = lerp( color, Fog::Apply( i.Position, i.ScreenPosition.xy, color ), 0.22 );

		color = any( isnan( color ) || isinf( color ) ) ? 0 : clamp( color, 0.0, 64.0 );
		return float4( Translucent ? color * o.Opacity : color, o.Opacity );
#else
		return 0;
#endif
	}
}

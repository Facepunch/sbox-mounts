// Apex Legends (R5 / RTech) Uber Surface Shader (r5_model.shader).
// Dedicated R5 shader cleanly separated from Titanfall 2's r2_model.shader.
// Supports 395+ reversed CBufUberStaticSingular Apex material & 3D FX shaders:
//  - Spec/Gloss PBR (_col, _nml BC5, _gls, _spc, _ao, _cav, _ilm, _opa) + baked RGBM/HDR lightmaps & real-time world lights
//  - 2-layer vertex/Z-Up/BlendMod blends (F_R5BLEND) + full-res triplanar RMAP landscape & dual-layer emissive (molten rock/lava)
//  - Dual UV distortion (UvDistortion + UvDistortion2, c_uvDistortionIntensity + c_uvDistortion2Intensity)
//  - Emissive Fresnel edge fade (c_emissiveEdgeFadeExponent/Inner/Outer), alpha edge/distance fade, alpha erosion dissolve
//  - Soft depth intersection fade (c_depthBlendScalar + Depth::GetLinear) for water, holosprays, energy discs, waterfalls
//  - Subsurface scattering & backlit foliage/skin/ice transmission (ScatterThickness + c_L0_transmittanceIntensityScale)
//  - Thin-film iridescence (IridescenceRamp LUT & c_iridescentViewFacingColor/Falloff)
//  - Anisotropic specular sheen (AnisoSpecDir + c_L0_anisoSpecStretchAmount) for hair & brushed metal
//  - High-tile RGB LED billboards, scrolling holo screens, wet puddle clearcoat, and 2-layer depth/caustic water.
import sbox.surface.v1;

#include "sbox/engine.slangh"

struct R5Read
{
	float2 Uv;
	float3 Color;          // tinted albedo (diffuse albedo in RTech spec/gloss PBR)
	float3 Albedo;         // diffuse albedo passed to LightMaterialWithSpecular
	float3 Specular;       // linear F0 specular reflectance directly from _spc
	float3 Normal;
	float Roughness;
	float Metalness;
	float Occlusion;
	float3 Emissive;
	float Opacity;
	float EmissiveAlpha;   // emissive alpha modulation (c_useAlphaModulateEmissive)
	float3 ScatterColor;   // backlit subsurface transmission tint (ScatterThickness)
	float AnisoBoost;      // anisotropic sheen intensity (AnisoSpecDir)
}

public struct R5ColorVaryings
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), DepthBias( 120, 1.0 )]
public struct R5Model : ISurface
{
	typealias Varyings = R5ColorVaryings;

	[Srgb] Texture2D Color;
	// BC5 tangent-space normal: X in red, Y in green (DirectX convention)
	[Srgb( false )] Texture2D Normal;
	[Srgb( false )] Texture2D Gloss;
	[Srgb] Texture2D Specular;
	[Srgb( false )] Texture2D Occlusion;
	[Srgb( false )] Texture2D Cavity;
	[Srgb] Texture2D Emissive;
	[Srgb( false )] Texture2D Opacity;

	// Apex Legends 2-layer blends, detail maps, animated emissive, distortion, SSS, iridescence & aniso textures
	[Srgb] Texture2D Color2;
	[Srgb( false )] Texture2D Normal2;
	[Srgb( false )] Texture2D Gloss2;
	[Srgb] Texture2D Specular2;
	[Srgb( false )] Texture2D BlendMod;
	[Srgb( false )] Texture2D R5Occlusion2;
	[Srgb( false )] Texture2D R5Cavity2;
	[Srgb( false )] Texture2D Detail;
	[Srgb( false )] Texture2D DetailNormal;
	[Srgb( false )] Texture2D Detail2;
	[Srgb( false )] Texture2D DetailNormal2;
	[Srgb] Texture2D EmissiveMultiply;
	[Srgb( false )] Texture2D UvDistortion;
	[Srgb( false )] Texture2D UvDistortion2;
	[Srgb( false )] Texture2D ScatterThickness;
	[Srgb] Texture2D TransmittanceTint;
	[Srgb( false )] Texture2D AnisoSpecDir;
	[Srgb] Texture2D IridescenceRamp;
	[Srgb] Texture2D Emissive2;
	[Srgb] Texture2D EmissiveMultiply2;
	[Srgb( false )] Texture2D Opacity2;

	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState RampSampler;

	// Baked sky lightmap (rBSP lump 0x62)
	[Srgb( false )] Texture2D LightmapColor;
	[Srgb( false )] Texture2D LightmapDirection;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState LightmapSampler;

	// Real-time lights baked into the lightmap (rBSP lumps 0x69, 0x7A, 0x36)
	[Srgb( false )] Texture2D R2RealTimeLightIds;
	[Srgb( false )] Texture2D R2RealTimeLightVisibility;
	[Srgb( false )] Texture2D R2WorldLights;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Premultiplied )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool DoubleSided;
	[Feature] bool Lightmap;
	[Feature, DepthBias] bool R2Decal;
	[Feature] bool R5Blend;

	float3 SkyLightColor;
	float LightmapScale = 1;
	float R5HdrLightmap;
	float UseColorAlpha;
	float R2AlphaReference = 0.5;
	bool FogEnabled = true;

	// CBufUberStatic constants
	float R2Unlit;
	float R2Hidden;
	float R5LedPanel;
	float3 R5IndirectFloor;
	float4 R2AlbedoTint = 1;                               // c_albedoTint, c_opacity
	float4 R2EmissiveTint = 1;                             // c_emissiveTint, c_useAlphaModulateEmissive
	float4 R2AlphaEdgeFade = float4( 0, 1, 1, 0 );         // exponent, inner, outer, enabled
	float3 R2AlphaDistanceFade = float3( 0, 1, 0 );        // scale, bias, enabled
	float4 R2UvRotScale = float4( 1, 0, 0, 1 );            // c_uv1RotScaleX, c_uv1RotScaleY
	float3 R2UvTranslate;                                  // c_uv1Translate, 1 when scroll rate
	float4 R5Tint2 = 1;                                    // Layer 2 albedo tint
	float4 R5BlendParams = float4( 0.5, 0, 0, 0 );         // x: tightness, y: hasBlendMod, z: useVertexTint, w: hasNormal2
	float4 R5Uv2RotScale = float4( 1, 0, 0, 1 );           // Layer 2 / EmissiveMultiply UV transform
	float4 R5Uv2Translate;                                 // xy: offset/rate, z: scroll, w: hasEmissiveMultiply
	float4 R5UvFlags;                                      // x: uv0 world-proj, y: uv2 world-proj, z: uvMod world-proj, w: >0.5 vert-alpha opacity (>1.5 blend2trans, >2.5 screenWater)
	float4 R5UvModRotScale = float4( 1, 0, 0, 1 );         // BlendMod / UvDistortion UV transform
	float4 R5UvModTranslate;                               // xy: offset/rate, z: scroll, w: dual scrolling water/normal blend
	float4 R5EmissiveUvRotScale = float4( 1, 0, 0, 1 );    // Emissive UV transform
	float4 R5EmissiveUvTranslate;                          // xy: offset/rate, z: scroll, w: >0.5 custom emissive UV (>1.5 + distOffset)
	float4 R5Distortion;                                   // xy: c_uvDistortionIntensity, z: hasUvDistortion, w: isWater
	float4 R5UvDist2RotScale = float4( 1, 0, 0, 1 );       // UvDistortion2 UV transform
	float4 R5UvDist2Translate;                             // xy: offset/rate, z: scroll, w: hasUvDistortion2
	float4 R5Distortion2;                                  // xy: c_uvDistortion2Intensity, z: targetMode (0=add dist1, 1=emissiveMul only, 2=albedo+nml+gls+ao), w: >0.5 emissive reads Uv2
	float4 R5ZUpParams = float4( 1, 1, 0, 0 );             // x: zUpMinCos, y: zUpMaxCos, z: zUpVertAlpha, w: useZUp
	float4 R5DetailUv0RotScale = float4( 1, 0, 0, 1 );     // Layer 0 detail/detailNormal UV transform
	float4 R5DetailUv0Translate;                           // xy: offset/rate, z: scroll, w: detail0Mode (0=off,1=overlay,2=mul2x,3=mul1x)
	float4 R5DetailUv1RotScale = float4( 1, 0, 0, 1 );     // Layer 1 detail2/detailNormal2 UV transform
	float4 R5DetailUv1Translate;                           // xy: offset/rate, z: scroll, w: detail1Mode (0=off,1=overlay,2=mul2x,3=mul1x)
	float4 R5DetailFlags;                                  // x: hasDetailNormal0, y: hasDetailNormal1, z: detail0WorldProj, w: detail1WorldProj
	float4 R5OpFlags;                                      // x: customOpacityUv (1=uvDet0, 2=uvDet1 on UV2, 3=uv2+dist, 4=r.Uv+dist), y: vertexTintEmissive, z: multiplyBaseAlpha, w: depthFadeScale
	float4 R5EmissiveEdgeFade = float4( 0, 1, 1, 0 );      // x: exp, y: inner, z: outer, w: enabled (94D7E1B460D9784F)
	float4 R5ScatterParams;                                // x: hasScatter, y: transmittanceScale, z: scatterAmount, w: isFoliage
	float4 R5IridescentColor;                              // xyz: c_iridescentViewFacingColor, w: mode (1=ramp LUT, 2=view-facing color)
	float R5IridescentFalloff = 1.0;                       // c_iridescentViewFacingFalloff
	float4 R5AnisoParams;                                  // xy: cosSinTheta, z: stretch, w: hasAniso
	float4 R5EmissiveTint2;                                // xyz: Layer 2 emissive tint, w: hasEmissive2
	float R5AlphaDissolve;                                 // c_alphaErosionHardness (smoothstep dissolve of alphaMask against vertexAlpha)
	float R5ExtraMode;                                     // 1=wet puddle clearcoat, 2=2-layer lava, 3=tiled base ZUp
	float R5WorldUvScale = 1.0;                            // 1/skyScale on in-world 3D skybox meshes
	float R5FogScale = 1.0;                                // c_fogScale (cb0[32].w)
	float4 R5WindParams;                                   // x: sway amplitude, y: speed, z: leaf flutter, w: height scale (<0 for hanging)

	// Scene-global Apex map cloud-mask sun shadow projection & authored map wind vector (bound via Scene.RenderAttributes)
	[Attribute( "R5CloudMask" ), Srgb] Texture2D g_tR5CloudMask;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState CloudMaskSampler;
	[Attribute( "R5CloudMaskRowU" )] float4 g_vR5CloudMaskRowU = float4( 0, 0, 0, 0 );
	[Attribute( "R5CloudMaskRowV" )] float4 g_vR5CloudMaskRowV = float4( 0, 0, 0, 0 );
	[Attribute( "R5CloudMaskParams" )] float4 g_vR5CloudMaskParams = float4( 0, 0, 0, 0 );
	[Attribute( "R5WindGlobal" )] float4 g_vR5WindGlobal = float4( 0, 0, 0, 0 );

	float3 SampleCloudMask( float3 worldPos )
	{
		if ( g_vR5CloudMaskParams.x < 0.5 )
			return float3( 1.0, 1.0, 1.0 );
		float2 uv = float2(
			dot( worldPos, g_vR5CloudMaskRowU.xyz ) + g_vR5CloudMaskRowU.w,
			dot( worldPos, g_vR5CloudMaskRowV.xyz ) + g_vR5CloudMaskRowV.w );
		if ( uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 )
			return float3( 1.0, 1.0, 1.0 );
		float3 cm = g_tR5CloudMask.Sample( CloudMaskSampler, uv ).rgb;
		return lerp( float3( 1.0, 1.0, 1.0 ), cm, saturate( g_vR5CloudMaskParams.y ) );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( R5WindParams.x <= 0.0001 && R5WindParams.z <= 0.0001 )
			return;

		float hScale = max( abs( R5WindParams.w ), 1.0 );
		float h = R5WindParams.w >= 0.0
			? saturate( max( v.ObjectPosition.z, 0.0 ) / hScale )
			: saturate( abs( v.ObjectPosition.z ) / hScale );
		float bend = h * h;

		float2 windDir = g_vR5WindGlobal.w > 0.5 ? g_vR5WindGlobal.xy : float2( 0.82, 0.57 );
		float windSpeedMul = g_vR5WindGlobal.w > 0.5 ? max( g_vR5WindGlobal.z, 0.4 ) : 1.0;
		float windLen = length( v.Wind.xy );
		if ( windLen > 0.05 )
			windDir = v.Wind.xy / windLen;
		float2 crossDir = float2( -windDir.y, windDir.x );

		float t = v.Time * R5WindParams.y * windSpeedMul;
		float worldPhase = dot( v.ObjectOrigin.xy, float2( 0.011, 0.0085 ) );
		float gust = sin( t + worldPhase ) * 0.65
				   + sin( t * 1.73 + worldPhase * 1.9 + 1.3 ) * 0.35;
		float gustStrength = 0.30 + 0.70 * ( gust * 0.5 + 0.5 );
		float sideSway = sin( t * 0.87 + worldPhase * 1.3 + 2.4 ) * 0.35;

		float3 disp = 0;
		disp.xy += ( windDir * ( gust * 0.75 + 0.25 ) + crossDir * sideSway ) * ( R5WindParams.x * bend );
		disp.z -= abs( gust ) * R5WindParams.x * 0.12 * bend;

		if ( R5WindParams.z > 0.0001 )
		{
			float vPhase = dot( v.Position, float3( 0.09, 0.11, 0.07 ) );
			float flutter = sin( t * 2.9 + vPhase ) * 0.6 + sin( t * 4.7 - vPhase * 1.4 ) * 0.4;
			float leafWeight = saturate( h * 1.35 );
			disp += ( v.Normal * 0.55 + float3( crossDir, 0.25 ) * 0.45 ) * ( flutter * R5WindParams.z * leafWeight * gustStrength );
		}

		v.Position += disp;
	}

	float3 ApplyApexDetail( float3 albedo, float3 detailTex, float mode )
	{
		if ( mode < 0.5 )
			return albedo;
		if ( mode > 2.5 )
			return albedo * detailTex;
		float3 d = saturate( detailTex - 0.001960784 );
		if ( mode > 1.5 )
			return albedo * ( d * 2.0 );
		float3 b = sqrt( max( albedo, 0.0 ) );
		float3 lo = 2.0 * b * d;
		float3 hi = 1.0 - 2.0 * ( 1.0 - b ) * ( 1.0 - d );
		float3 over = lerp( hi, lo, step( d, 0.5 ) );
		return over * over;
	}

	float2 CombineNormalSlopes( float2 baseXy, float2 detailXy )
	{
		float2 slope = baseXy + detailXy;
		float d2 = dot( slope, slope );
		return d2 > 0.92 ? slope * rsqrt( 1.0 + ( d2 - 0.92 ) ) : slope;
	}

	float2 WorldPlaneCoord( float3 pos, float3 n )
	{
		float3 an = abs( n );
		if ( an.z >= an.x && an.z >= an.y )
			return float2( pos.x, -pos.y );
		if ( an.x >= an.y )
			return float2( pos.y, -pos.z );
		return float2( pos.x, -pos.z );
	}

	float3 TriplanarWeights( float3 n )
	{
		float3 w = pow( max( abs( n ), 1e-4 ), 6.0 );
		return w / max( w.x + w.y + w.z, 1e-5 );
	}

	float4 SampleTriplanar( SurfaceInput<Varyings> i, MaterialTexture2D tex, float4 rotScale, float3 transScroll, float3 w, float2 offset )
	{
		float3 wp = i.Position * R5WorldUvScale;
		if ( w.z > 0.96 )
			return i.Sample( tex, EvalApexUv( float2( wp.x, -wp.y ), rotScale, transScroll, i.Time ) + offset );
		if ( w.x > 0.96 )
			return i.Sample( tex, EvalApexUv( float2( wp.y, -wp.z ), rotScale, transScroll, i.Time ) + offset );
		if ( w.y > 0.96 )
			return i.Sample( tex, EvalApexUv( float2( wp.x, -wp.z ), rotScale, transScroll, i.Time ) + offset );
		float4 s = 0;
		if ( w.z > 0.01 ) s += i.Sample( tex, EvalApexUv( float2( wp.x, -wp.y ), rotScale, transScroll, i.Time ) + offset ) * w.z;
		if ( w.x > 0.01 ) s += i.Sample( tex, EvalApexUv( float2( wp.y, -wp.z ), rotScale, transScroll, i.Time ) + offset ) * w.x;
		if ( w.y > 0.01 ) s += i.Sample( tex, EvalApexUv( float2( wp.x, -wp.z ), rotScale, transScroll, i.Time ) + offset ) * w.y;
		return s;
	}

	float2 EvalApexUv( float2 baseUv, float4 rotScale, float3 transScroll, float time )
	{
		return float2( dot( baseUv, rotScale.xy ), dot( baseUv, rotScale.zw ) )
			+ transScroll.xy * ( transScroll.z > 0.5 ? time : 1.0 );
	}

	R5Read Read( SurfaceInput<Varyings> i )
	{
		R5Read r;
		r.ScatterColor = 0;
		r.AnisoBoost = 0;

		bool proj0 = R5UvFlags.x > 0.5;
		bool proj2 = R5UvFlags.y > 0.5;
		bool projMod = R5UvFlags.z > 0.5;
		bool projDet0 = R5DetailFlags.z > 0.5;
		bool projDet1 = R5DetailFlags.w > 0.5;
		float3 triW = TriplanarWeights( i.Normal );
		if ( proj0 || proj2 || projMod || projDet0 || projDet1 )
		{
			float3 face = abs( cross( ddx( i.Position ), ddy( i.Position ) ) );
			float3 weights = ( triW + 0.005 ) * face * face;
			float total = weights.x + weights.y + weights.z;
			if ( total > 1e-15 ) triW = weights / total;
		}
		float2 worldUv = WorldPlaneCoord( i.Position * R5WorldUvScale, i.Normal );
		float2 baseUv0 = proj0 ? worldUv : i.Uv;
		float2 baseUv2 = proj2 ? worldUv : i.Uv;
		float2 baseUvMod = projMod ? worldUv : i.Uv;
		float2 baseUvDet0 = projDet0 ? worldUv : i.Uv;
		float2 baseUvDet1 = projDet1 ? worldUv : i.Uv;

		r.Uv = EvalApexUv( baseUv0, R2UvRotScale, R2UvTranslate, i.Time );
		float2 uv2 = EvalApexUv( baseUv2, R5Uv2RotScale, R5Uv2Translate.xyz, i.Time );
		float2 uvMod = EvalApexUv( baseUvMod, R5UvModRotScale, R5UvModTranslate.xyz, i.Time );
		float2 uvDet0 = EvalApexUv( baseUvDet0, R5DetailUv0RotScale, R5DetailUv0Translate.xyz, i.Time );
		float2 uvDet1 = EvalApexUv( baseUvDet1, R5DetailUv1RotScale, R5DetailUv1Translate.xyz, i.Time );

		bool isWater = R5Distortion.w > 0.5;
		bool isPuddle = R5ExtraMode > 0.5 && R5ExtraMode < 1.5;
		bool isLavaBlend = R5ExtraMode > 1.5 && R5ExtraMode < 2.5;
		bool isTiledBaseZUp = R5ExtraMode > 2.5 && R5ExtraMode < 3.5;
		bool isWaterScreen = R5ExtraMode > 3.5 && R5ExtraMode < 4.5;

		// Primary + Secondary UV distortion (1AF622755FA4A551 campfire, 87C56A3BF834F0EB epic weapons, 71843C9E5F5DEC6C Sentinel, 8F48787B3863650C clover)
		float2 distOffset = 0;
		if ( R5Distortion.z > 0.5 )
		{
			float2 flow;
			if ( isWaterScreen )
			{
				float2 distUv = EvalApexUv( i.Uv, R5UvDist2RotScale, R5UvDist2Translate.xyz, i.Time );
				flow = i.Sample( UvDistortion, distUv ).rg * 2.0 - 1.0;
			}
			else if ( isWater && R5Blend )
				flow = ( proj0 ? SampleTriplanar( i, UvDistortion, R2UvRotScale, R2UvTranslate, triW, 0 ).rg : i.Sample( UvDistortion, r.Uv ).rg ) * 2.0 - 1.0;
			else
			{
				float2 distUv = ( R5LedPanel > 1.5 || R5Distortion2.w > 0.5 )
					? EvalApexUv( i.Uv2, R5UvModRotScale, R5UvModTranslate.xyz, i.Time )
					: uvMod;
				flow = ( projMod ? SampleTriplanar( i, UvDistortion, R5UvModRotScale, R5UvModTranslate.xyz, triW, 0 ).rg : i.Sample( UvDistortion, distUv ).rg ) * 2.0 - 1.0;
			}
			distOffset = flow * R5Distortion.xy;
		}

		float2 dist2Offset = 0;
		if ( R5UvDist2Translate.w > 0.5 )
		{
			float2 uvDist2 = EvalApexUv( i.Uv, R5UvDist2RotScale, R5UvDist2Translate.xyz, i.Time );
			float2 flow2 = i.Sample( UvDistortion2, uvDist2 ).rg * 2.0 - 1.0;
			dist2Offset = flow2 * R5Distortion2.xy;
			if ( R5Distortion2.z < 0.5 || R5Distortion2.z > 1.5 )
				distOffset += dist2Offset;
		}

		bool distortBase = isWater || R5EmissiveUvTranslate.w > 1.5 || R5OpFlags.x > 3.5 || R5Distortion2.z > 1.5;
		float2 waterOff0 = distortBase ? distOffset : 0;
		float2 colorUv = r.Uv + waterOff0;
		float4 color = proj0 ? SampleTriplanar( i, Color, R2UvRotScale, R2UvTranslate, triW, waterOff0 ) : i.Sample( Color, colorUv );
		if ( R5DetailUv0Translate.w > 0.5 )
		{
			float3 det0 = projDet0 ? SampleTriplanar( i, Detail, R5DetailUv0RotScale, R5DetailUv0Translate.xyz, triW, waterOff0 ).rgb : i.Sample( Detail, uvDet0 + waterOff0 ).rgb;
			color.rgb = ApplyApexDetail( color.rgb, det0, R5DetailUv0Translate.w );
		}
		color.rgb *= R2AlbedoTint.rgb;

		float2 xy = isWaterScreen
			? ( ( proj2 ? SampleTriplanar( i, Normal, R5Uv2RotScale, R5Uv2Translate.xyz, triW, 0 ).rg : i.Sample( Normal, uv2 ).rg ) * 2.0 - 1.0 )
			: ( ( isWater && R5Blend )
				? ( ( proj2 ? SampleTriplanar( i, Normal, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ).rg : i.Sample( Normal, uv2 + waterOff0 ).rg ) * 2.0 - 1.0 )
				: ( ( proj0 ? SampleTriplanar( i, Normal, R2UvRotScale, R2UvTranslate, triW, waterOff0 ).rg : i.Sample( Normal, colorUv ).rg ) * 2.0 - 1.0 ) );
		if ( R5DetailFlags.x > 0.5 )
		{
			float2 dxy0 = ( projDet0 ? SampleTriplanar( i, DetailNormal, R5DetailUv0RotScale, R5DetailUv0Translate.xyz, triW, 0 ).rg : i.Sample( DetailNormal, uvDet0 ).rg ) * 2.0 - 1.0;
			xy = CombineNormalSlopes( xy, dxy0 );
		}
		float gloss = isWaterScreen
			? ( proj2 ? SampleTriplanar( i, Gloss, R5Uv2RotScale, R5Uv2Translate.xyz, triW, 0 ).r : i.Sample( Gloss, uv2 ).r )
			: ( isTiledBaseZUp ? i.Sample( Gloss, i.Uv ).r : ( proj0 ? SampleTriplanar( i, Gloss, R2UvRotScale, R2UvTranslate, triW, waterOff0 ).r : i.Sample( Gloss, colorUv ).r ) );
		float3 specular = isTiledBaseZUp ? i.Sample( Specular, i.Uv ).rgb : ( proj0 ? SampleTriplanar( i, Specular, R2UvRotScale, R2UvTranslate, triW, waterOff0 ).rgb : i.Sample( Specular, colorUv ).rgb );

		float layerWeight = 0.0;
		if ( R5Blend )
		{
			float blend;
			if ( R5ZUpParams.w > 0.5 && !isWater )
			{
				float denom = R5ZUpParams.x - R5ZUpParams.y;
				float zUp = abs( denom ) > 1e-4
					? saturate( ( i.Normal.z - R5ZUpParams.y ) / denom )
					: step( R5ZUpParams.y, i.Normal.z );
				blend = zUp * ( R5ZUpParams.w > 1.5 ? saturate( i.Varyings.Color.a ) : R5ZUpParams.z );
			}
			else
			{
				blend = saturate( i.Varyings.Color.a );
			}
			if ( R5BlendParams.y > 0.5 )
			{
				float mod = isTiledBaseZUp
					? i.Sample( BlendMod, i.Uv ).r
					: ( isLavaBlend
						? ( proj0 ? SampleTriplanar( i, BlendMod, R2UvRotScale, R2UvTranslate, triW, 0 ).r : i.Sample( BlendMod, r.Uv ).r )
						: ( projMod ? SampleTriplanar( i, BlendMod, R5UvModRotScale, R5UvModTranslate.xyz, triW, waterOff0 ).r : i.Sample( BlendMod, uvMod + waterOff0 ).r ) );
				float ramp = max( R5BlendParams.x, 0.0 );
				blend = saturate( ( blend - ramp ) + ( mod + blend ) * ramp );
			}
			layerWeight = blend;
			float4 color2 = isWaterScreen
				? i.Sample( Color2, i.Uv )
				: ( isLavaBlend
					? ( proj0 ? SampleTriplanar( i, Color2, R2UvRotScale, R2UvTranslate, triW, 0 ) : i.Sample( Color2, r.Uv ) )
					: ( proj2 ? SampleTriplanar( i, Color2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ) : i.Sample( Color2, uv2 + waterOff0 ) ) );
			if ( R5DetailUv1Translate.w > 0.5 )
			{
				float3 det1 = projDet1 ? SampleTriplanar( i, Detail2, R5DetailUv1RotScale, R5DetailUv1Translate.xyz, triW, waterOff0 ).rgb : i.Sample( Detail2, uvDet1 + waterOff0 ).rgb;
				color2.rgb = ApplyApexDetail( color2.rgb, det1, R5DetailUv1Translate.w );
			}
			color2.rgb *= R5Tint2.rgb;
			color.rgb = lerp( color.rgb, color2.rgb, blend );
			if ( isWater )
				color.a = lerp( color.a, color2.a, blend );
			if ( R5BlendParams.w > 0.5 )
			{
				float2 xy2 = ( isLavaBlend
					? ( proj0 ? SampleTriplanar( i, Normal2, R2UvRotScale, R2UvTranslate, triW, 0 ).rg : i.Sample( Normal2, r.Uv ).rg )
					: ( proj2 ? SampleTriplanar( i, Normal2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ).rg : i.Sample( Normal2, uv2 + waterOff0 ).rg ) ) * 2.0 - 1.0;
				if ( R5DetailFlags.y > 0.5 )
				{
					float2 dxy1 = ( projDet1 ? SampleTriplanar( i, DetailNormal2, R5DetailUv1RotScale, R5DetailUv1Translate.xyz, triW, 0 ).rg : i.Sample( DetailNormal2, uvDet1 ).rg ) * 2.0 - 1.0;
					xy2 = CombineNormalSlopes( xy2, dxy1 );
				}
				xy = lerp( xy, xy2, blend );
			}
			else if ( isWaterScreen )
			{
				xy *= ( 1.0 - blend );
			}
			float gloss2 = isLavaBlend
				? ( proj0 ? SampleTriplanar( i, Gloss2, R2UvRotScale, R2UvTranslate, triW, 0 ).r : i.Sample( Gloss2, r.Uv ).r )
				: ( proj2 ? SampleTriplanar( i, Gloss2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ).r : i.Sample( Gloss2, uv2 + waterOff0 ).r );
			float3 spec2 = isLavaBlend
				? ( proj0 ? SampleTriplanar( i, Specular2, R2UvRotScale, R2UvTranslate, triW, 0 ).rgb : i.Sample( Specular2, r.Uv ).rgb )
				: ( proj2 ? SampleTriplanar( i, Specular2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ).rgb : i.Sample( Specular2, uv2 + waterOff0 ).rgb );
			gloss = lerp( gloss, gloss2, blend );
			specular = lerp( specular, spec2, blend );
		}
		else if ( ( isWater || R5UvModTranslate.w > 0.5 ) && R5BlendParams.w > 0.5 )
		{
			float2 xy2 = ( proj2 ? SampleTriplanar( i, Normal2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, -distOffset * 0.7 ).rg : i.Sample( Normal2, uv2 - distOffset * 0.7 ).rg ) * 2.0 - 1.0;
			if ( isWater )
			{
				float2 slope = xy + xy2;
				xy = slope * rsqrt( 1.0 + dot( slope, slope ) );
			}
			else
				xy = clamp( ( xy + xy2 ) * 0.65, -0.95, 0.95 );
		}

		float3 vertRgbLin = SrgbGammaToLinear( saturate( i.Varyings.Color.rgb ) );
		if ( R5BlendParams.z > 0.5 )
			color.rgb *= vertRgbLin;
		color.rgb *= i.VertexTint.rgb;
		r.Occlusion = isTiledBaseZUp
			? ( i.Sample( Occlusion, i.Uv ).r * i.Sample( Cavity, i.Uv ).r )
			: ( proj0 ? ( SampleTriplanar( i, Occlusion, R2UvRotScale, R2UvTranslate, triW, 0 ).r * SampleTriplanar( i, Cavity, R2UvRotScale, R2UvTranslate, triW, 0 ).r ) : ( i.Sample( Occlusion, colorUv ).r * i.Sample( Cavity, colorUv ).r ) );

		if ( R5Blend )
		{
			float ao2 = proj2 ? SampleTriplanar( i, R5Occlusion2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ).r : i.Sample( R5Occlusion2, uv2 + waterOff0 ).r;
			float cavity2 = proj2 ? SampleTriplanar( i, R5Cavity2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, waterOff0 ).r : i.Sample( R5Cavity2, uv2 + waterOff0 ).r;
			r.Occlusion = lerp( r.Occlusion, ao2 * cavity2, layerWeight );
		}

		// Emissive + EmissiveMultiply + optional Layer 2 Emissive2 (molten rock / lava skybox DF7D4CCF0E46F112)
		float2 emBaseUv = ( R5LedPanel > 1.5 || R5Distortion2.w > 0.5 ) ? i.Uv2 : i.Uv;
		float2 emUv = R5EmissiveUvTranslate.w > 0.5
			? EvalApexUv( emBaseUv, R5EmissiveUvRotScale, R5EmissiveUvTranslate.xyz, i.Time )
			: ( isWater ? colorUv : emBaseUv );
		if ( ( R5Distortion.z > 0.5 || R5UvDist2Translate.w > 0.5 ) && R5Distortion2.z < 0.5 && ( R5LedPanel > 1.5 || R5Distortion2.w > 0.5 || R5EmissiveUvTranslate.w > 1.5 || R5Uv2Translate.w <= 0.5 ) )
			emUv += distOffset;
		float3 emissiveSample = i.Sample( Emissive, emUv ).rgb;
		float3 emMulSample = 1.0;
		if ( R5Uv2Translate.w > 0.5 )
		{
			float2 emMulOff = isWaterScreen
				? 0
				: ( ( R5Distortion2.z > 0.5 && R5Distortion2.z < 1.5 )
					? dist2Offset
					: ( ( R5LedPanel > 0.5 || ( R5EmissiveUvTranslate.w > 0.5 && R5EmissiveUvTranslate.w < 1.5 && !isLavaBlend ) ) ? 0 : distOffset ) );
			float2 emMulBaseUv = ( R5Distortion2.w > 0.5 ) ? i.Uv : uv2;
			emMulSample = proj2
				? SampleTriplanar( i, EmissiveMultiply, R5Uv2RotScale, R5Uv2Translate.xyz, triW, emMulOff ).rgb
				: i.Sample( EmissiveMultiply, emMulBaseUv + emMulOff ).rgb;
			emissiveSample *= emMulSample;
		}
		if ( R5LedPanel > 0.5 )
			emissiveSample *= 1.85;
		r.Emissive = emissiveSample * R2EmissiveTint.rgb * i.VertexTint.rgb;
		if ( R5Blend && R5EmissiveTint2.w > 0.5 )
		{
			float3 emMul2 = R5EmissiveTint2.w > 1.5
				? ( proj2 ? SampleTriplanar( i, EmissiveMultiply2, R5Uv2RotScale, R5Uv2Translate.xyz, triW, 0 ).rgb : i.Sample( EmissiveMultiply2, uv2 ).rgb )
				: emMulSample;
			float3 em2 = i.Sample( Emissive2, isWaterScreen ? i.Uv : emUv ).rgb * emMul2 * R5EmissiveTint2.rgb * i.VertexTint.rgb;
			r.Emissive = lerp( r.Emissive, em2, layerWeight );
		}
		if ( R5OpFlags.y > 0.5 )
		{
			r.Emissive *= vertRgbLin;
			if ( R5Blend && !isWater )
				r.Emissive *= ( 1.0 - layerWeight );
		}

		// Opacity + alpha dissolve + distance/edge/depth fades
		bool highTileLedMask = ( Translucent || Additive ) && ( abs( R2UvRotScale.x ) >= 4.0 || abs( R2UvRotScale.w ) >= 4.0 );
		float2 opaUv = R5OpFlags.x > 3.5
			? ( r.Uv + distOffset )
			: ( R5OpFlags.x > 2.5
				? ( uv2 + distOffset )
				: ( R5OpFlags.x > 1.5
					? EvalApexUv( i.Uv2, R5DetailUv1RotScale, R5DetailUv1Translate.xyz, i.Time )
					: ( R5OpFlags.x > 0.5
						? uvDet0
						: ( highTileLedMask ? i.Uv : ( ( ( R5Distortion.z > 0.5 || R5UvDist2Translate.w > 0.5 ) && ( Translucent || Additive ) ) ? ( r.Uv + distOffset ) : r.Uv ) ) ) ) );
		float baseAlpha = ( UseColorAlpha > 0.5 || R5OpFlags.z > 0.5 ) ? color.a : 1.0;
		float opacity;
		float vertFade = 1.0;
		float opaTexSample = i.Sample( Opacity, opaUv ).r;
		if ( R5Blend && R5BlendParams.y >= 0.0 )
		{
			float opa2Sample = i.Sample( Opacity2, uv2 ).r;
			opaTexSample = lerp( opaTexSample, opa2Sample, layerWeight );
		}
		if ( R5AlphaDissolve > 0.0001 )
		{
			float alphaMask = baseAlpha * opaTexSample * R2AlbedoTint.a;
			float va = saturate( i.Varyings.Color.a * i.VertexTint.a );
			float soft = clamp( 1.0 - R5AlphaDissolve, 1e-5, 1.0 );
			float t = saturate( ( ( 1.0 - va ) - alphaMask + soft ) / ( 2.0 * soft ) );
			float sm = 1.0 - t * t * ( 3.0 - 2.0 * t );
			opacity = sm * min( alphaMask * 10.0, 1.0 );
			vertFade = sm;
		}
		else
		{
			opacity = baseAlpha * opaTexSample * R2AlbedoTint.a * i.VertexTint.a;
			if ( R5UvFlags.w > 0.5 )
			{
				float va = saturate( i.Varyings.Color.a );
				if ( R5UvFlags.w > 1.5 )
				{
					if ( R5BlendParams.y > 0.5 )
					{
						float mod = projMod ? SampleTriplanar( i, BlendMod, R5UvModRotScale, R5UvModTranslate.xyz, triW, 0 ).r : i.Sample( BlendMod, uvMod ).r;
						float ramp = max( R5BlendParams.x, 0.0 );
						va = 1.0 - saturate( ( va - ramp ) + ( mod + va ) * ramp );
					}
					else
					{
						va = 1.0 - va;
					}
				}
				vertFade = va;
				opacity *= va;
			}
		}

		float3 fromCamera = i.Position - i.Camera;
		float cameraDistance = length( fromCamera );
		float3 viewDir = fromCamera * rsqrt( max( dot( fromCamera, fromCamera ), 1e-6 ) );
		if ( R2AlphaDistanceFade.z > 0.5 )
			opacity *= saturate( cameraDistance * R2AlphaDistanceFade.x + R2AlphaDistanceFade.y );
		float rawFacing = saturate( abs( dot( i.Normal, viewDir ) ) );
		if ( R2AlphaEdgeFade.w > 0.5 )
		{
			float edge = pow( saturate( 1.0 - rawFacing ), max( R2AlphaEdgeFade.x, 0.01 ) );
			opacity *= saturate( lerp( R2AlphaEdgeFade.y, R2AlphaEdgeFade.z, edge ) );
		}
		// Exact DXIL Emissive Fresnel edge fade (94D7E1B460D9784F: energy orbs, shields, visors, heirlooms)
		if ( R5EmissiveEdgeFade.w > 0.5 )
		{
			float eEdge = pow( saturate( 1.0 - rawFacing ), max( R5EmissiveEdgeFade.x, 0.01 ) );
			r.Emissive *= max( lerp( R5EmissiveEdgeFade.y, R5EmissiveEdgeFade.z, eEdge ), 0.0 );
		}
#if PROGRAM != VFX_PROGRAM_VS
		if ( R5OpFlags.w > 0.0001 && ( Translucent || Additive ) )
		{
			float sceneLinear = Depth::GetLinear( i.ScreenPosition.xy );
			float pixelLinear = Depth::Linearize( i.ScreenPosition.z );
			if ( sceneLinear > 0.01 && pixelLinear > 0.01 )
			{
				if ( isWater )
				{
					float depthRatio = max( sceneLinear / max( pixelLinear, 1e-3 ) - 1.0, 0.0 );
					float waterDepth = depthRatio * abs( dot( fromCamera, i.Normal ) );
					float shoreFade = saturate( waterDepth * R5OpFlags.w );
					opacity *= shoreFade;
					float bodyAbsorption = saturate( 1.0 - exp( -waterDepth * 0.018 ) );
					opacity = max( opacity, bodyAbsorption * 0.85 * shoreFade * vertFade * R2AlbedoTint.a );
				}
				else
				{
					// Exact DXIL c_depthBlendScalar soft intersection fade (holosprays 2A262A1638BC6A38, energy discs 780BFBE52A8BDEC9, hover beams, waterfalls)
					float depthDiff = max( sceneLinear - pixelLinear, 0.0 );
					opacity *= saturate( depthDiff * R5OpFlags.w );
				}
			}
		}
#endif
		if ( isWater && Translucent )
		{
			color.rgb += r.Emissive * 0.22;
			r.Emissive = 0;
		}

		// Reconstruct world-space normal first so Iridescence, Anisotropy & SSS use exact per-pixel perturbed normals
		float3 tangentNormal = float3( xy.x, -xy.y, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
		float3 nWs = i.Normal * rsqrt( max( dot( i.Normal, i.Normal ), 1e-6 ) );
		float tuLen2 = dot( i.TangentU, i.TangentU );
		float tvLen2 = dot( i.TangentV, i.TangentV );
		float3 tU = tuLen2 > 1e-6 ? i.TangentU * rsqrt( tuLen2 ) : 0;
		float3 tV = tvLen2 > 1e-6 ? i.TangentV * rsqrt( tvLen2 ) : 0;
		float3 combinedN = tangentNormal.x * tU + tangentNormal.y * tV + tangentNormal.z * nWs;
		float cnLen2 = dot( combinedN, combinedN );
		r.Normal = cnLen2 > 1e-6 ? combinedN * rsqrt( cnLen2 ) : nWs;
		// Artist-authored grass & foliage cards use upward-facing hemisphere normals; TwoSided negates backfaces into -Z (pitch black), so restore +Z!
		if ( DoubleSided && R5ScatterParams.w > 0.5 && r.Normal.z < 0.0 )
			r.Normal = -r.Normal;

		float ndotv = clamp( abs( dot( r.Normal, viewDir ) ), 1e-4, 1.0 );

		// Thin-Film Iridescence (exact DXIL 1818CC3EDA526E0C Seer hair LUT + FFD57820BB961E9D Mythic feathers Fresnel shift)
		if ( R5IridescentColor.w > 1.5 )
		{
			float iridFactor = pow( ndotv, max( R5IridescentFalloff, 0.25 ) );
			color.rgb = lerp( color.rgb, color.rgb * R5IridescentColor.rgb, saturate( iridFactor * 0.75 ) );
		}
		else if ( R5IridescentColor.w > 0.5 )
		{
			float3 iridLut = IridescenceRamp.Sample( RampSampler, float2( ndotv, 0.5 ) ).rgb;
			color.rgb *= iridLut;
		}

		// Subsurface Scattering & Backlit Foliage/Skin/Ice Transmission (exact DXIL 058FF3DECB7265DB, 785CBD4A72019AF9 & 1818CC3EDA526E0C)
		if ( R5ScatterParams.x > 0.5 )
		{
			float thickness = i.Sample( ScatterThickness, i.Uv ).r;
			float thinness = saturate( 1.0 - thickness );
			float tPow = 2.0 - 3.0 * saturate( 0.25 - thickness );
			float3 tTint = R5ScatterParams.x > 1.5 ? i.Sample( TransmittanceTint, i.Uv ).rgb : float3( 1.0, 1.0, 1.0 );
			float3 transmit = pow( max( color.rgb, 1e-4 ), tPow ) * thinness * tTint;
			float sssScale = R5ScatterParams.w > 0.5
				? clamp( R5ScatterParams.y * 0.22, 0.04, 0.35 )
				: clamp( ( R5ScatterParams.y + R5ScatterParams.z ) * 0.14, 0.02, 0.22 );
			r.ScatterColor = transmit * sssScale;
		}

		// Anisotropic Specular Sheen (FC2BAFE37E9864D6 hair, 33E45F0501CA24D5 armor, CB2060AD34199F3B brushed metal)
		if ( R5AnisoParams.w > 0.5 )
		{
			float2 aDir = i.Sample( AnisoSpecDir, i.Uv ).rg * 2.0 - 1.0;
			float3 anisoT = normalize( aDir.x * tU + aDir.y * tV + 1e-5 * nWs );
			float tdotv = dot( anisoT, viewDir );
			float sinTH = sqrt( saturate( 1.0 - tdotv * tdotv ) );
			float sheen = pow( sinTH, lerp( 6.0, 18.0, saturate( gloss ) ) ) * clamp( R5AnisoParams.z, 0.15, 0.85 );
			r.AnisoBoost = sheen * 0.22;
		}

		r.Opacity = opacity;
		r.EmissiveAlpha = ( R2EmissiveTint.w > 0.5 || Additive ) ? opacity : 1.0;

		r.Color = color.rgb;
		r.Albedo = isPuddle ? color.rgb * 0.42 : color.rgb;
		r.Specular = isPuddle ? float3( 0.04, 0.04, 0.04 ) : ( ( isWater && !isWaterScreen ) ? float3( 0.025, 0.025, 0.025 ) : max( specular, float3( 0.02, 0.02, 0.02 ) ) );
		r.Metalness = 0.0;
		r.Roughness = isPuddle ? clamp( 1.0 - gloss, 0.02, 0.14 ) : saturate( 1.0 - gloss );
		if ( isWater && !isWaterScreen )
		{
			float grazing = pow( 1.0 - saturate( abs( dot( r.Normal, viewDir ) ) ), 5.0 );
			float waterRough = clamp( 1.0 - gloss, 0.035, 0.32 );
			r.Roughness = R5Blend ? lerp( waterRough, saturate( 1.0 - gloss ), layerWeight ) : waterRough;
			if ( Translucent )
			{
				float coverage = saturate( r.Opacity );
				r.Opacity = lerp( coverage, 1.0, grazing * saturate( coverage * 3.0 ) * ( 1.0 - layerWeight ) );
			}
		}
		return r;
	}

	void Output( R5Read r, inout SurfaceOutput o )
	{
		o.Albedo = r.Albedo;
		o.Normal = r.Normal;
		o.Roughness = r.Roughness;
		o.Metalness = r.Metalness;
		o.AmbientOcclusion = r.Occlusion;
		o.AmbientOcclusionDirectSpecular = 0.35;
		o.Emission = r.Emissive;
		o.Opacity = r.Opacity;
		o.AlphaTestReference = R2AlphaReference;
		o.Unlit = R2Unlit > 0.5;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		Output( Read( i ), o );
	}

	float SkyVisibility( float3 normal, float3 direction )
	{
		float strength2 = dot( direction, direction );
		float facing = dot( normal, direction );
		return saturate( ( max( strength2, facing ) + facing ) * sqrt( strength2 ) * 0.5 );
	}

	float3 WorldLight( uint index, float3 positionWs, float3 normal )
	{
		float4 position = R2WorldLights.Load( int3( 0, index, 0 ) );
		float4 color = R2WorldLights.Load( int3( 1, index, 0 ) );
		uint kind = (uint)color.w;
		if ( kind & 4 )
			return 0;
		float4 spot = R2WorldLights.Load( int3( 2, index, 0 ) );
		float4 attenuation = R2WorldLights.Load( int3( 3, index, 0 ) );
		float3 toLight = position.xyz - positionWs;
		float distance2 = dot( toLight, toLight );
		float3 l = toLight * rsqrt( max( distance2, 1e-6 ) );
		float falloff;
		if ( kind & 1 )
		{
			float window = max( 1.0 - ( attenuation.w * distance2 ) * ( attenuation.w * distance2 ), 0.0 );
			falloff = window * window / ( distance2 + 1.0 );
		}
		else
		{
			float x2 = saturate( max( distance2 * position.w * position.w, attenuation.w ) );
			falloff = 1.0 + attenuation.y * sqrt( x2 ) + attenuation.z * x2;
		}
		if ( kind & 2 )
		{
			float cone = saturate( spot.w + dot( spot.xyz, l ) );
			falloff *= lerp( cone, cone * cone, attenuation.x );
		}
		return color.rgb * max( falloff, 0.0 ) * saturate( dot( normal, l ) );
	}

	float3 RealTimeLights( float3 positionWs, float3 normal, float2 lightmapUv )
	{
		uint2 size = R2RealTimeLightIds.Size();
		if ( size.x <= 1 )
			return 0;
		int2 texel = int2( lightmapUv * float2( size ) );
		uint4 indices = (uint4)round( R2RealTimeLightIds.Load( int3( texel, 0 ) ) * 65535.0 );
		uint2 visSize = R2RealTimeLightVisibility.Size();
		float4 visibility;
		if ( visSize.y > size.y )
		{
			float2 top = R2RealTimeLightVisibility.SampleLevel( LightmapSampler, float2( lightmapUv.x, lightmapUv.y * 0.5 ), 0 ).rg;
			float2 bot = R2RealTimeLightVisibility.SampleLevel( LightmapSampler, float2( lightmapUv.x, lightmapUv.y * 0.5 + 0.5 ), 0 ).rg;
			visibility = float4( top.x, top.y, bot.x, bot.y );
		}
		else
		{
			visibility = R2RealTimeLightVisibility.SampleLevel( LightmapSampler, lightmapUv, 0 );
		}
		float3 total = 0;
		[unroll]
		for ( int slot = 0; slot < 4; slot++ )
		{
			if ( indices[slot] != 65535 )
				total += WorldLight( indices[slot], positionWs, normal ) * visibility[slot];
		}
		return total;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		if ( R2Hidden > 0.5 )
			discard;
		R5Read r = Read( i );
		Output( r, o );
		if ( AlphaTest && ( Translucent || Additive ) )
			clip( r.Opacity - R2AlphaReference );
		bool fog = FogEnabled && R5FogScale > 0.01 && lighting.FogEnabled();

		if ( Additive )
		{
			float transmittance = fog ? lerp( 1.0, Fog::Transmittance( i.Position, i.ScreenPosition.xy ), saturate( R5FogScale ) ) : 1.0;
			float3 addCol = ( r.Color * r.Opacity + r.Emissive * r.EmissiveAlpha ) * transmittance;
			addCol = any( isnan( addCol ) || isinf( addCol ) ) ? 0 : clamp( addCol, 0.0, 64.0 );
			return float4( addCol, 1.0 );
		}

		if ( Translucent && R2Unlit > 1.5 )
		{
			float transmittance = fog ? lerp( 1.0, Fog::Transmittance( i.Position, i.ScreenPosition.xy ), saturate( R5FogScale ) ) : 1.0;
			float3 partCol = r.Color * r.Opacity * transmittance;
			partCol = any( isnan( partCol ) || isinf( partCol ) ) ? 0 : clamp( partCol, 0.0, 64.0 );
			return float4( partCol, 0.0 );
		}

		if ( R2Unlit > 0.5 )
		{
			float3 unlit = fog ? lerp( r.Color, Fog::Apply( i.Position, i.ScreenPosition.xy, r.Color ), saturate( R5FogScale ) ) : r.Color;
			if ( Translucent )
			{
				float3 outCol = unlit * r.Opacity + r.Emissive * r.EmissiveAlpha;
				outCol = any( isnan( outCol ) || isinf( outCol ) ) ? 0 : clamp( outCol, 0.0, 64.0 );
				return float4( outCol, r.Opacity );
			}
			float3 solidUnlit = unlit + r.Emissive;
			solidUnlit = any( isnan( solidUnlit ) || isinf( solidUnlit ) ) ? 0 : clamp( solidUnlit, 0.0, 64.0 );
			return float4( solidUnlit, 1.0 );
		}

		float3 indirect = 0;
		if ( Lightmap )
		{
			float4 baked = LightmapColor.Sample( LightmapSampler, i.Uv2 );
			float3 direction = LightmapDirection.Sample( LightmapSampler, i.Uv2 ).rgb * 2.007874 - 1.0;
			float3 bounce = R5HdrLightmap > 0.5 ? baked.rgb : baked.rgb * ( baked.a * 3.984375 + 0.015625 );
			indirect = bounce * saturate( dot( o.Normal, i.Normal ) )
				+ SkyLightColor * SkyVisibility( o.Normal, direction );
			o.Emission += o.Albedo * ( 1.0 - o.Metalness ) * RealTimeLights( i.Position, o.Normal, i.Uv2 ) * LightmapScale;
		}

		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterialWithSpecular( o, r.Specular );
		if ( Lightmap )
			light.IndirectDiffuse = max( indirect * LightmapScale, R5IndirectFloor );
		if ( g_vR5CloudMaskParams.x > 0.5 )
		{
			float3 cloudShadow = SampleCloudMask( i.Position );
			light.Diffuse *= cloudShadow;
			light.Specular *= cloudShadow;
		}

		if ( Translucent && R5ExtraMode > 0.5 && R5ExtraMode < 1.5 )
		{
			float3 toCam = i.Position - i.Camera;
			float3 vDir = toCam * rsqrt( max( dot( toCam, toCam ), 1e-6 ) );
			float fresnel = pow( 1.0 - saturate( abs( dot( o.Normal, vDir ) ) ), 4.0 );
			float puddleMask = saturate( o.Opacity );
			float wetAlpha = puddleMask * lerp( 0.30, 0.72, fresnel );
			float3 diffPart = ( light.Diffuse + light.IndirectDiffuse * light.DiffuseOcclusion ) * o.Albedo;
			float3 specPart = ( light.Specular + light.IndirectSpecular * light.SpecularOcclusion ) * lerp( 0.85, 1.35, fresnel );
			float3 outCol = diffPart * wetAlpha + specPart * puddleMask;
			if ( fog )
				outCol = lerp( outCol, Fog::Apply( i.Position, i.ScreenPosition.xy, outCol ), saturate( R5FogScale ) );
			outCol = any( isnan( outCol ) || isinf( outCol ) ) ? 0 : clamp( outCol, 0.0, 64.0 );
			return float4( outCol, wetAlpha );
		}

		float3 color = light.Color( o );

		// Subsurface backlit transmission (grass, foliage, skin, creatures, crystals, ice) scaled by scene illumination
		if ( R5ScatterParams.x > 0.5 )
		{
			float3 lightEnv = light.Diffuse + light.IndirectDiffuse;
			color += r.ScatterColor * lightEnv * o.AmbientOcclusion;
		}

		// Anisotropic hair & brushed metal sheen
		if ( r.AnisoBoost > 0.001 )
		{
			float3 specEnv = light.Diffuse + light.IndirectDiffuse + light.Specular;
			color += r.Specular * specEnv * r.AnisoBoost * o.AmbientOcclusion;
		}

		// Fallback specular bounce only when no cubemap IBL is contributing on metallic/high-spec surfaces
		float maxSpec = max( r.Specular.r, max( r.Specular.g, r.Specular.b ) );
		if ( maxSpec > 0.18 )
		{
			float specLuma = dot( light.IndirectSpecular, float3( 0.2126, 0.7152, 0.0722 ) );
			if ( specLuma < 0.06 )
			{
				float3 toCam = i.Position - i.Camera;
				float3 vDir = toCam * rsqrt( max( dot( toCam, toCam ), 1e-6 ) );
				float3 envBounce = Lightmap ? max( indirect * LightmapScale, R5IndirectFloor ) : max( light.IndirectDiffuse, float3( 0.14, 0.16, 0.20 ) );
				float fresnel = lerp( 0.40, 1.0, pow( 1.0 - saturate( abs( dot( o.Normal, vDir ) ) ), 3.0 ) );
				color += r.Specular * envBounce * fresnel * lerp( 0.35, 0.12, o.Roughness ) * o.AmbientOcclusion * saturate( 1.0 - specLuma * 16.0 );
			}
		}

		if ( fog )
			color = lerp( color, Fog::Apply( i.Position, i.ScreenPosition.xy, color ), saturate( R5FogScale ) );
		color = any( isnan( color ) || isinf( color ) ) ? 0 : clamp( color, 0.0, 64.0 );
		return float4( Translucent ? color * o.Opacity : color, o.Opacity );
#else
		return 0;
#endif
	}
}

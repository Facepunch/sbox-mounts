// Apex Legends (R5) EFCT v38 particle / trail / rope / shockwave shader (CBufSpriteCard + CBufRefractStatic).
// Reversed directly from 125 Apex DXIL effect shaders:
//  - Unified Premultiplied + Additive blend weight (c_additiveBlendWeight: 0 = alpha blend, 1 = pure additive, 0..1 = hybrid fire+smoke)
//  - Smooth flipbook cross-frame blending (i.Uv = frame A, i.Uv2 = frame B, Tangent.w / BlendFrac in Color/Uv2)
//  - Soft particle depth feathering via scene depth buffer (c_depthFeatherScale: 58 FX shaders)
//  - Secondary scrolling mask texture (albedoMultiplyTexture + c_uv2RotScale/Translate: 26 FX shaders)
//  - Exact 1D/2D colorRampTexture lookup (37 FX shaders: smoke, fire, glow, energy rings, electric arcs)
//  - Smoothstep alpha erosion / dissolve (c_alphaErosionHardness: flag & 32 in 4D2E0D27206E1B20)
//  - Alpha test discard (c_alphaTestRef), distance fade (c_alphaDistanceFade), edge/Fresnel fade (c_alphaEdgeFade)
//  - Refractive shockwave / distortion ring shading (CBufRefractStatic: 5 FX shaders)
import sbox.surface.v1;

#include "sbox/engine.slangh"

public struct R5ParticleVaryings
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), ShaderFlagOf( "bWantsFBCopyTexture", "Refract" )]
public struct R5Particle : ISurface
{
	typealias Varyings = R5ParticleVaryings;

	[Engine( EngineResource.FrameBufferCopy )] Texture2D FrameBufferCopy;
	[Srgb] Texture2D Color;
	[Srgb] Texture2D Ramp;
	[Srgb] Texture2D AlbedoMultiply;
	[Srgb( false )] Texture2D RefractNormal;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState RampSampler;

	[Feature, Blend( BlendMode.Premultiplied )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature] bool Refract;
	[Feature, TwoSided] bool DoubleSided;

	float Overbright = 1.0;
	float HasRamp = 0.0;
	float AlphaFromLuma = 0.0;
	float MultiplyAlpha = 0.0;
	float FogEnabled = 1.0;

	// Reversed CBufSpriteCard & CBufRefractStatic uniforms
	float AdditiveBlendWeight = 0.0;                   // c_additiveBlendWeight (0=alpha, 1=additive in unified premult mode)
	float DepthFeatherScale = 0.0;                     // c_depthFeatherScale (soft particle intersection fade, 1/fadeUnits)
	float AlphaErosion = 0.0;                          // c_alphaErosionHardness (0=off, >0 smoothstep erosion against vc.a)
	float AlphaTestRef = 0.0;                          // c_alphaTestRef (discard below threshold)
	float HasAlbedoMultiply = 0.0;                     // >0.5 sample AlbedoMultiply with Uv2RotScale/Translate
	float HasFlipbookBlend = 0.0;                      // >0.5 cross-fade i.Uv (frame A) and i.Uv2 (frame B, bucket*2 packed in Uv2.x)
	float RefractMode = 0.0;                           // >0.5 CBufRefractStatic shockwave / distortion ring mode
	float4 Uv1RotScale = float4( 1, 0, 0, 1 );         // c_uv1RotScaleX, c_uv1RotScaleY
	float4 Uv1Translate = float4( 0, 0, 0, 0 );        // xy: translate/scroll, z: scrollFlag, w: fogColorFactor
	float4 Uv2RotScale = float4( 1, 0, 0, 1 );         // c_uv2RotScaleX, c_uv2RotScaleY
	float4 Uv2Translate = float4( 0, 0, 0, 0 );        // xy: translate/scroll, z: scrollFlag, w: rampOffset
	float4 AlphaEdgeFade = float4( 0, 1, 1, 0 );       // exp, inner, outer, enabled
	float4 AlphaDistFade = float4( 0, 1, 0, 0 );       // scale, bias, enabled, refractScale

	float2 EvalUv( float2 uv, float4 rs, float3 tr, float time )
	{
		return float2( dot( uv, rs.xy ), dot( uv, rs.zw ) ) + tr.xy * ( tr.z > 0.5 ? time : 1.0 );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Albedo = 0;
		o.Roughness = 1;
		o.Metalness = 0;
		o.Unlit = true;
		o.Opacity = 1;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		float4 vc = i.Varyings.Color;
		float2 uvA = EvalUv( i.Uv, Uv1RotScale, Uv1Translate.xyz, i.Time );
		float4 tex = i.Sample( Color, uvA );

		// Smooth cross-frame flipbook interpolation (exact 2DArray slice lerp from 2D30D519616F6A10 / CB17FBA958474B67)
		if ( HasFlipbookBlend > 0.5 )
		{
			float bucket = floor( max( i.Uv2.x, 0.0 ) * 0.5 );
			float frameFrac = saturate( bucket / 63.0 );
			if ( frameFrac > 0.001 )
			{
				float2 rawUv2 = float2( i.Uv2.x - bucket * 2.0, i.Uv2.y );
				float2 uvB = EvalUv( rawUv2, Uv1RotScale, Uv1Translate.xyz, i.Time );
				float4 texB = i.Sample( Color, uvB );
				tex = lerp( tex, texB, frameFrac );
			}
		}

		// Secondary scrolling holographic / energy-trail mask (albedoMultiplyTexture: 6491916D9D381985 / 82F844CE55AEF461)
		if ( HasAlbedoMultiply > 0.5 )
		{
			float2 mulUv = EvalUv( i.Uv, Uv2RotScale, Uv2Translate.xyz, i.Time );
			float4 mulTex = i.Sample( AlbedoMultiply, mulUv );
			tex.rgb *= mulTex.rgb;
			tex.a *= mulTex.a;
		}

		// CBufRefractStatic shockwave / heat-haze / portal real screen-space refraction (exact DXIL 32400682AC72953E / 1755C59F755C137C)
		if ( RefractMode > 0.5 )
		{
			float4 nSample = i.Sample( RefractNormal, uvA );
			float3 nDecoded = nSample.rgb * 2.86766 - 1.43945;
			float nLen = max( length( nDecoded ), 1e-4 );
			float2 nxy = nDecoded.xy / nLen;
			float opMask = saturate( tex.a * vc.a );
			if ( opMask < 0.005 )
				discard;
			if ( Refract )
			{
				float slopeMask = smoothstep( 0.03, 0.28, length( nxy ) );
				float refrAlpha = opMask * slopeMask;
				if ( refrAlpha < 0.005 )
					discard;
				float2 offset = nxy * refrAlpha * clamp( AlphaDistFade.w * 0.035, 0.004, 0.14 );
				float2 refrUv = clamp( i.ScreenUv + offset, 0.002, 0.998 );
				float3 bg = FrameBufferCopy.SampleLevel( RampSampler, refrUv * i.FrameBufferUvScale, 0 ).rgb;
				float3 tint = lerp( float3( 1.0, 1.0, 1.0 ), vc.rgb, vc.a * slopeMask );
				float3 outRgb = bg * tint * refrAlpha;
				outRgb = any( isnan( outRgb ) || isinf( outRgb ) ) ? 0 : clamp( outRgb, 0.0, 32.0 );
				return float4( outRgb, refrAlpha );
			}
			float slope = saturate( length( nxy ) * max( AlphaDistFade.w, 1.0 ) );
			float mask = opMask * slope;
			if ( mask < 0.005 )
				discard;
			float3 rimCol = vc.rgb * ( 0.35 + 0.65 * slope ) * max( Overbright, 0.25 );
			float outAlpha = saturate( mask * 0.42 );
			float3 outRgb = rimCol * outAlpha;
			outRgb = any( isnan( outRgb ) || isinf( outRgb ) ) ? 0 : clamp( outRgb, 0.0, 16.0 );
			return float4( outRgb, outAlpha * 0.35 );
		}

		float3 texRgb = tex.rgb;
		float texAlpha = tex.a;

		if ( AlphaFromLuma > 0.5 )
			texAlpha = max( texRgb.r, max( texRgb.g, texRgb.b ) );

		// Exact DXIL colorRampTexture 2D LUT lookup (2D30D519616F6A10 & 82F844CE55AEF461)
		if ( HasRamp > 0.5 )
		{
			float luma = saturate( max( texRgb.r, max( texRgb.g, texRgb.b ) ) );
			float rampU = saturate( luma + Uv2Translate.w );
			float4 ramped = Ramp.Sample( RampSampler, float2( rampU, luma ) );
			texRgb = ramped.rgb;
			texAlpha *= max( ramped.a, luma );
		}

		// Exact DXIL particle alpha erosion / smoothstep dissolve (4D2E0D27206E1B20 flag & 32)
		float alpha;
		if ( AlphaErosion > 0.001 )
		{
			float soft = clamp( 1.0 - AlphaErosion, 1e-5, 1.0 );
			float t = saturate( ( ( 1.0 - texAlpha ) - vc.a + soft ) / ( 2.0 * soft ) );
			alpha = ( 1.0 - t * t * ( 3.0 - 2.0 * t ) ) * min( texAlpha * 10.0, 1.0 );
		}
		else
		{
			alpha = saturate( texAlpha * vc.a );
		}

		// Soft particle depth feathering against scene depth (c_depthFeatherScale: 58 FX shaders!)
		if ( DepthFeatherScale > 0.0001 )
		{
			float sceneLinear = Depth::GetLinear( i.ScreenPosition.xy );
			float pixelLinear = Depth::Linearize( Depth::Normalize( i.ScreenPosition.z ), i.ScreenPosition.xy );
			if ( sceneLinear > 0.01 && pixelLinear > 0.01 )
			{
				float depthDiff = max( sceneLinear - pixelLinear, 0.0 );
				alpha *= saturate( depthDiff * DepthFeatherScale );
			}
		}

		// Distance & view-angle edge fades (c_alphaDistanceFade / c_alphaEdgeFade)
		float3 fromCamera = i.Position - i.Camera;
		float camDist = length( fromCamera );
		if ( DepthFeatherScale > 0.0001 )
			alpha *= smoothstep( 12.0, 56.0, camDist );
		if ( AlphaDistFade.z > 0.5 )
			alpha *= saturate( camDist * AlphaDistFade.x + AlphaDistFade.y );
		if ( AlphaEdgeFade.w > 0.5 )
		{
			float3 vDir = fromCamera * rsqrt( max( dot( fromCamera, fromCamera ), 1e-6 ) );
			float facing = saturate( abs( dot( i.Normal, vDir ) ) );
			float edge = pow( saturate( 1.0 - facing ), max( AlphaEdgeFade.x, 0.01 ) );
			alpha *= saturate( lerp( AlphaEdgeFade.y, AlphaEdgeFade.z, edge ) );
		}

		if ( AlphaTestRef > 0.001 && alpha < AlphaTestRef )
			discard;

		float3 rgb = texRgb * vc.rgb * max( Overbright, 0.05 );
		bool fog = FogEnabled > 0.5 && lighting.FogEnabled();

		if ( Additive )
		{
			float transmittance = fog ? Fog::Transmittance( i.Position, i.ScreenPosition.xy ) : 1.0;
			float weight = MultiplyAlpha > 0.5 ? alpha : vc.a;
			float3 addCol = rgb * weight * transmittance;
			addCol = any( isnan( addCol ) || isinf( addCol ) ) ? 0 : clamp( addCol, 0.0, 64.0 );
			return float4( addCol, 1.0 );
		}

		// Unified Premultiplied + Additive blend weight (Respawn blend0 = 0x70030206):
		// AdditiveBlendWeight = 0 -> pure premultiplied translucent; 1 -> pure additive (out.a = 0); 0..1 -> hybrid fire+smoke!
		float addW = saturate( AdditiveBlendWeight );
		if ( fog )
		{
			float3 fogged = Fog::Apply( i.Position, i.ScreenPosition.xy, rgb );
			float trans = Fog::Transmittance( i.Position, i.ScreenPosition.xy );
			rgb = lerp( fogged, rgb * trans, addW );
		}
		float3 trCol = rgb * alpha;
		trCol = any( isnan( trCol ) || isinf( trCol ) ) ? 0 : clamp( trCol, 0.0, 64.0 );
		return float4( trCol, alpha * ( 1.0 - addW ) );
#else
		return 0;
#endif
	}
}

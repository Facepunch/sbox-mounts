import sbox.surface.v1;
#include "envmap.hlsl"
#include "source_detail.hlsl"

// Source BSP displacements store the three upper-layer weights in GBA.
public struct DisplacementPaint
{
	public float4 Blend : TEXCOORD4;
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.Color ), Stream( Stream.SecondaryUv )]
public struct FourWayBlend : ISurface
{
	typealias Varyings = DisplacementPaint;

	[ParameterKey( "Color" )] [Srgb] Texture2D Color;
	[ParameterKey( "Color2" )] [Srgb] Texture2D Color2;
	[ParameterKey( "Color3" )] [Srgb] Texture2D Color3;
	[ParameterKey( "Color4" )] [Srgb] Texture2D Color4;
	[ParameterKey( "Normal" )] Texture2D Normal;
	[ParameterKey( "Normal2" )] Texture2D Normal2;
	[ParameterKey( "Normal3" )] Texture2D Normal3;
	[ParameterKey( "Normal4" )] Texture2D Normal4;
	[ParameterKey( "SourceLightmap" )] Texture2D SourceLightmapLinear;
	[ParameterKey( "SourceLightmap" ), Srgb] Texture2D SourceLightmapSrgb;
	[ParameterKey( "SourceLightmap1" )] Texture2D SourceLightmap1Linear;
	[ParameterKey( "SourceLightmap1" ), Srgb] Texture2D SourceLightmap1Srgb;
	[ParameterKey( "SourceLightmap2" )] Texture2D SourceLightmap2Linear;
	[ParameterKey( "SourceLightmap2" ), Srgb] Texture2D SourceLightmap2Srgb;
	[ParameterKey( "SourceLightmap3" )] Texture2D SourceLightmap3Linear;
	[ParameterKey( "SourceLightmap3" ), Srgb] Texture2D SourceLightmap3Srgb;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState LightmapFilter;

	[Feature, ParameterKey( "SourceLightmap" )] bool SourceLightmapEnabled;
	[Feature] bool SourceLightmapHdr;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	Texture2D Detail;
	float SourceHasDetail;
	int SourceDetailMode;
	float SourceDetailBlendFactor = 1;
	float SourceDetailAlphaPresent = 1;
	float SourceDetailSrgb;
	float3 SourceDetailTint = 1;
	float3 LayerDetailFactors = 1;
	float3 SourceDetailTransformU = float3( 1, 0, 0 );
	float3 SourceDetailTransformV = float3( 0, 1, 0 );
	float SourceAlpha = 1;
	float SourceVertexColor;
	float SourceVertexAlpha;
	float SourceUseBaseAlpha = 1;
	float4 SourceTextureAlphaPresence = 1;
	float SourceBlendTintByBaseAlpha;
	float SourceBlendTintColorOverBase;
	float SourceSelfIllum;
	Texture2D SelfIllumMask;
	float SourceHasSelfIllumMask;
	float3 SourceSelfIllumTint = 1;
	float SourceSelfIllumFresnel;
	[ParameterKey( "SourceSelfIllumFresnel" )] float3 SelfIllumFresnelParams = float3( 0, 1, 1 );
	float SourceReceiveDecals = 1;
	[Srgb] TextureCube EnvCube;
	[Srgb] Texture2D EnvSphere;
	float SourceHasEnvSphere;
	Texture2D EnvMask;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState EnvFilter;
	float SourceEnvMap;
	float SourceHasEnvCube;
	float SourceHasEnvMask;
	int SourceEnvMask;
	float SourceEnvMaskInvert;
	float SourceEnvMip;
	float SourceEnvRoughness;
	float3 SourceEnvTint = 1;
	float3 SourceEnvContrast;
	float3 SourceEnvSaturation = 1;
	float SourceFresnelReflection = 1;
	float4 SourceEnvOrigin;
	float3 SourceEnvMins;
	float3 SourceEnvMaxs;
	float3 SourceEnvMaskTransformU = float3( 1, 0, 0 );
	float3 SourceEnvMaskTransformV = float3( 0, 1, 0 );
	bool FogEnabled = true;
	[Attribute( "SourceWaterFog" )] float4 SourceWaterFog;
	float SourceAlphaTestReference = 0.5;
	float SourceLightmapScale = 1;
	float SourceSeamlessScale;
	float SourceHasBumpLightmap;
	float SourceDiffuseBumpLighting = 1;
	float SourceSsBump;
	float SourceNormalScale = 1;
	float SourceNormalYSign = 1;
	float SourceHasNormal;
	int SourceNormalEncoding;
	float3 LayerNormalFactors;
	float3 LayerNormalEncodings;
	float3 SourceColorTint = 1;
	float3 SourceBaseTransformU = float3( 1, 0, 0 );
	float3 SourceBaseTransformV = float3( 0, 1, 0 );
	float3 SourceNormalTransformU = float3( 1, 0, 0 );
	float3 SourceNormalTransformV = float3( 0, 1, 0 );

	float4 Layer1Range = float4( 0, 1, 0, 1 );
	float4 Layer2Range = float4( 0, 1, 0, 1 );
	float4 Layer3Range = float4( 0, 1, 0, 1 );
	float4 Layer4Range = float4( 0, 1, 0, 1 );
	float4 Layer2Controls = float4( 1, 1, 1, 0 );
	float4 Layer3Controls = float4( 1, 1, 1, 0 );
	float4 Layer4Controls = float4( 1, 1, 1, 0 );

	float4 SampleLayer( SurfaceInput<Varyings> i, MaterialTexture2D image, float2 uv, float2 scale )
	{
		if ( SourceSeamlessScale == 0 )
			return i.Sample( image, uv * scale );
		float3 p = i.Position * SourceSeamlessScale;
		float3 w = i.Normal * i.Normal;
		return i.Sample( image, p.zy * scale ) * w.x + i.Sample( image, p.xz * scale ) * w.y + i.Sample( image, p.xy * scale ) * w.z;
	}

	static float Luminance( float3 color, float2 range )
	{
		return smoothstep( range.x, range.y, dot( color, float3( 0.299, 0.587, 0.114 ) ) );
	}

	float BlendLayer( SurfaceInput<Varyings> i, MaterialTexture2D image, float2 uv, float weight,
		float4 range, float4 controls, inout float4 color, inout float luminance )
	{
		float4 next = SampleLayer( i, image, uv, controls.xy );
		float lum = Luminance( next.rgb, range.xy );
		float amount = smoothstep( range.z, range.w, weight * (1 + lerp( 1 - luminance, lum, controls.z )) );
		color = lerp( color, controls.w == 0 ? next : 2 * color * next, amount );
		luminance = lerp( luminance, lum, amount );
		return amount;
	}

	float4 ReadNormal( SurfaceInput<Varyings> i, MaterialTexture2D image, float2 uv, float2 scale, float encoding )
	{
		float4 texel = SampleLayer( i, image, uv, scale );
		if ( SourceSsBump > 0.5 ) return texel;
		return float4( encoding == 1 ? ComputeNormalFromRGTexture( texel.xy ) : texel.rgb * 2 - 1, texel.a );
	}

	static const float3 BasisX = float3( 0.81649658, 0, 0.57735027 );
	static const float3 BasisY = float3( -0.40824829, 0.70710678, 0.57735027 );
	static const float3 BasisZ = float3( -0.40824829, -0.70710678, 0.57735027 );

	float3 EvaluateLayers( SurfaceInput<Varyings> i, inout SurfaceOutput o, out float3 detailLighting, out float3 envMask )
	{
		float3 uv = float3( i.Uv, 1 );
		float2 baseUv = float2( dot( uv, SourceBaseTransformU ), dot( uv, SourceBaseTransformV ) );
		float4 color = SampleLayer( i, Color, baseUv, 1 );
		float lum = Luminance( color.rgb, Layer1Range.xy );
		float3 weights = i.Varyings.Blend.gba;
		float3 factors;
		factors.x = BlendLayer( i, Color2, baseUv, weights.x, Layer2Range, Layer2Controls, color, lum );
		factors.y = BlendLayer( i, Color3, baseUv, weights.y, Layer3Range, Layer3Controls, color, lum );
		factors.z = BlendLayer( i, Color4, baseUv, weights.z, Layer4Range, Layer4Controls, color, lum );
		color.a = lerp( 1, color.a, saturate( SourceTextureAlphaPresence.x ) );
		bool blendTint = SourceBlendTintByBaseAlpha > 0.5 && SourceSelfIllum <= 0;
		if ( !blendTint && SourceSeamlessScale == 0 ) color.rgb *= SourceColorTint;
		float3 tint = i.VertexTint.rgb;
		if ( SourceSeamlessScale == 0 ) tint *= lerp( 1, i.Varyings.Color.rgb, saturate( SourceVertexColor ) );
		detailLighting = 1;
		float3 normal = float3( 0, 0, 1 );
		float3 lightmapNormal = normal;
		float normalAlpha = 1;
		if ( SourceHasNormal > 0 )
		{
			float2 nUv = float2( dot( uv, SourceNormalTransformU ), dot( uv, SourceNormalTransformV ) );
			float4 n = ReadNormal( i, Normal, nUv, 1, SourceNormalEncoding );
			float3 blend = factors * LayerNormalFactors;
			if ( blend.x > 0 ) n = lerp( n, ReadNormal( i, Normal2, nUv, Layer2Controls.xy, LayerNormalEncodings.x ), blend.x );
			if ( blend.y > 0 ) n = lerp( n, ReadNormal( i, Normal3, nUv, Layer3Controls.xy, LayerNormalEncodings.y ), blend.y );
			if ( blend.z > 0 ) n = lerp( n, ReadNormal( i, Normal4, nUv, Layer4Controls.xy, LayerNormalEncodings.z ), blend.z );
			lightmapNormal = n.xyz;
			normalAlpha = lerp( 1, n.a, saturate( SourceTextureAlphaPresence.z ) );
			if ( SourceSsBump > 0.5 ) n.xyz = BasisX * n.x + BasisY * n.y + BasisZ * n.z;
			n.xy *= float2( SourceNormalScale, -SourceNormalScale * SourceNormalYSign );
			normal = SourceNormalize( n.xyz );
		}
		envMask = 1;
		if ( SourceEnvMap > 0 && SourceHasEnvSphere <= 0.5 )
		{
			if ( SourceEnvMask == 1 ) envMask = 1 - color.a;
			else if ( SourceEnvMask == 2 ) envMask = normalAlpha;
			else if ( SourceEnvMask == 3 ) envMask = dot( color.rgb, float3( 0.299, 0.587, 0.114 ) );
			else if ( SourceHasEnvMask > 0.5 )
			{
				float2 maskUv = float2( dot( uv, SourceEnvMaskTransformU ), dot( uv, SourceEnvMaskTransformV ) );
				envMask = i.Sample( EnvMask, maskUv ).rgb;
			}
			envMask = lerp( saturate( envMask ), 1 - saturate( envMask ), saturate( SourceEnvMaskInvert ) );
		}
		if ( SourceHasDetail > 0.5 )
		{
			float2 detailUv = float2( dot( uv, SourceDetailTransformU ), dot( uv, SourceDetailTransformV ) );
			float4 detail = i.Sample( Detail, detailUv );
			detail.a = lerp( 1, detail.a, saturate( SourceDetailAlphaPresent ) );
			if ( SourceDetailSrgb > 0.5 ) detail.rgb = SrgbGammaToLinear( detail.rgb );
			detail.rgb *= SourceDetailTint;
			float amount = lerp( saturate( SourceDetailBlendFactor ), LayerDetailFactors.x, factors.x );
			amount = lerp( amount, LayerDetailFactors.y, factors.y );
			amount = lerp( amount, LayerDetailFactors.z, factors.z );
			SourceDetail( color, detail, normal, o.Emission, amount, SourceDetailMode, SourceLightmapEnabled );
			o.Emission *= tint;
			if ( SourceDetailMode == 10 ) detailLighting = 2 * detail.rgb;
		}
		o.Normal = TransformNormal( normal, i.Normal, i.TangentU, i.TangentV );
		if ( blendTint )
		{
			float3 tinted = lerp( color.rgb * SourceColorTint, SourceColorTint, SourceBlendTintColorOverBase );
			color.rgb = lerp( color.rgb, tinted, color.a );
		}
		o.Albedo = color.rgb * tint;
		if ( SourceSelfIllum > 0 )
		{
			float3 mask = color.aaa;
			float brightness = 1;
			if ( SourceSelfIllumFresnel > 0.5 )
			{
				brightness = SelfIllumFresnelParams.y;
				float bias = brightness != 0 ? SelfIllumFresnelParams.x / brightness : 0;
				float facing = saturate( dot( normalize( i.Normal ), i.View ) );
				mask *= saturate( lerp( bias, 1, pow( facing, SelfIllumFresnelParams.z ) ) );
			}
			else if ( SourceHasSelfIllumMask > 0.5 )
				mask = i.Sample( SelfIllumMask, baseUv ).rgb;
			mask = saturate( mask * SourceSelfIllum );
			o.Emission += o.Albedo * SourceSelfIllumTint * mask * brightness;
			o.Albedo *= 1 - mask;
		}
		color.a = lerp( 1, color.a, blendTint ? 0 : saturate( SourceUseBaseAlpha ) );
		o.Opacity = ( AlphaTest || Translucent ) ? saturate( color.a * SourceAlpha * i.VertexTint.a * lerp( 1, i.Varyings.Color.a, saturate( SourceVertexAlpha ) ) ) : 1;
		o.AlphaTestReference = SourceAlphaTestReference;
		o.Roughness = SourceEnvMap > 0 ? saturate( SourceEnvRoughness ) : 1;
		return lightmapNormal;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 detailLighting, envMask;
		EvaluateLayers( i, o, detailLighting, envMask );
	}

	float3 ReadLightmap( SurfaceInput<Varyings> i, MaterialTexture2D linearMap, MaterialTexture2D srgbMap )
	{
		return SourceLightmapHdr ? i.Sample( linearMap, i.Uv2, LightmapFilter ).rgb : i.Sample( srgbMap, i.Uv2, LightmapFilter ).rgb;
	}

	float3 SampleLightmap( SurfaceInput<Varyings> i, float3 n, float3 detailLighting )
	{
		if ( SourceHasBumpLightmap <= 0.5 || SourceHasNormal <= 0.5 || SourceDiffuseBumpLighting <= 0.5 )
			return ReadLightmap( i, SourceLightmapLinear, SourceLightmapSrgb );

		float3 weights = n;
		if ( SourceSsBump <= 0.5 )
		{
			weights = saturate( float3( dot( n, BasisX ), dot( n, BasisY ), dot( n, BasisZ ) ) );
			weights *= weights * detailLighting;
			weights /= max( weights.x + weights.y + weights.z, 1e-20 );
		}
		return weights.x * ReadLightmap( i, SourceLightmap1Linear, SourceLightmap1Srgb )
			+ weights.y * ReadLightmap( i, SourceLightmap2Linear, SourceLightmap2Srgb )
			+ weights.z * ReadLightmap( i, SourceLightmap3Linear, SourceLightmap3Srgb );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float3 detailLighting, envMask;
		float3 lightmapNormal = EvaluateLayers( i, o, detailLighting, envMask );
		if ( SourceReceiveDecals > 0.5 ) o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		float3 color = light.Color( o );
		float3 indirectDiffuse = light.IndirectDiffuse;
		if ( SourceLightmapEnabled )
		{
			float3 baked = SampleLightmap( i, lightmapNormal, detailLighting );
			baked *= ( SourceLightmapHdr ? 16 : 4.5947938 ) * SourceLightmapScale;
			indirectDiffuse = baked;
			color += ( baked * o.Albedo - light.IndirectDiffuse * light.DiffuseColor ) * light.DiffuseOcclusion;
		}
		if ( SourceEnvMap > 0 && SourceHasEnvSphere > 0.5 )
		{
			float2 uv = normalize( reflect( -i.View, o.Normal ) ).xy;
			float3 reflection = 0.5 * i.Sample( EnvSphere, uv ).rgb * SourceColorTint * ( light.Diffuse + indirectDiffuse );
			color += ( reflection - light.IndirectSpecular ) * light.SpecularOcclusion;
		}
		else if ( SourceEnvMap > 0 )
		{
			float3 reflection;
			if ( SourceHasEnvCube > 0.5 )
			{
				float3 direction = reflect( -i.View, o.Normal );
				if ( SourceEnvOrigin.w > 0 )
				{
					float3 p = clamp( i.Position - SourceEnvOrigin.xyz, SourceEnvMins, SourceEnvMaxs );
					float3 hit = max( ( SourceEnvMaxs - p ) / direction, ( SourceEnvMins - p ) / direction );
					hit = select( direction != 0, hit, 3.402823466e+38 );
					direction = p + min( hit.x, min( hit.y, hit.z ) ) * direction;
				}
				reflection = i.SampleLevel( EnvCube, direction, max( 0, SourceEnvMip ), EnvFilter ).rgb;
			}
			else reflection = lighting.Environment( o.Normal, o.Roughness );
			reflection = SourceBoundEnvmap( reflection ) * envMask * SourceEnvTint * SourceEnvMap;
			reflection = lerp( reflection, reflection * reflection, saturate( SourceEnvContrast ) );
			reflection = lerp( dot( reflection, float3( 0.299, 0.587, 0.114 ) ), reflection, SourceEnvSaturation );
			reflection *= lerp( SourceFresnelReflection, 1, pow( 1 - saturate( dot( o.Normal, i.View ) ), 5 ) );
			color += ( reflection - light.IndirectSpecular ) * light.SpecularOcclusion;
		}
		float4 result = float4( FogEnabled ? lighting.Fog( color ) : color, o.Opacity );
		if ( SourceWaterFog.w > 0 )
		{
			float fog = saturate( SourceWaterFog.w / i.ScreenPosition.w );
			result.rgb = lerp( result.rgb, SourceWaterFog.rgb, fog * fog );
		}
		return result;
	}
}

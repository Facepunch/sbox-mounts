// Titanfall 2 (RTech) surface material migrated to Borealis ISurface:
// _col albedo, _nml BC5 normal, _gls gloss, _spc specular colour, _ao, _cav, _ilm emissive, _opa opacity.
import sbox.surface.v1;
#include "r2_height_fog.hlsl"

public struct R2VertexPaint
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Standard ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "translucent", "Translucent || Additive || R2Hidden" ),
	ShaderFlagOf( "DoNotCastShadows", "Translucent || Additive || R2Hidden" )]
public struct R2Model : ISurface
{
	typealias Varyings = R2VertexPaint;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Premultiplied )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool DoubleSided;
	[Feature] bool Lightmap;
	[Feature, ParameterKey( "R2_VertexColor" )] bool R2VertexColor;
	[Feature, ParameterKey( "R2_Hidden" ), Blend( BlendMode.Premultiplied )] bool R2Hidden;

	[Sampler( Filter.Anisotropic, Address.Wrap, 4 )] SamplerState SurfaceSampler;
	[Sampler( Filter.Bilinear, Address.Wrap )] SamplerState AuxSampler;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState LightmapSampler;

	[ParameterKey( "Color" ), Opacity, Srgb] Texture2D Color;
	[ParameterKey( "Normal" )] Texture2D Normal;
	[ParameterKey( "Gloss" )] Texture2D Gloss;
	[ParameterKey( "Specular" ), Srgb] Texture2D Specular;
	Texture2D Occlusion;
	Texture2D Cavity;
	[Srgb] Texture2D Emissive;
	[Srgb] Texture2D EmissiveMultiply;
	Texture2D Opacity;
	Texture2D LayerBlend;
	[ParameterKey( "Color2" ), Srgb] Texture2D Color2;
	[ParameterKey( "Normal2" )] Texture2D Normal2;
	[ParameterKey( "Gloss2" )] Texture2D Gloss2;
	[ParameterKey( "Specular2" ), Srgb] Texture2D Specular2;

	// Baked sky lightmap (rBSP lump 0x62) and real-time world light tables (lumps 0x69, 0x7A, 0x36).
	Texture2D LightmapColor;
	Texture2D LightmapDirection;
	Texture2D R2RealTimeLightIds;
	Texture2D R2RealTimeLightVisibility;
	Texture2D R2WorldLights;

	float3 SkyLightColor = 0;
	float LightmapScale = 1;

	float UseColorAlpha = 0;
	float R2AlphaReference = 0.5;

	// CBufUberStatic parameters driven by RespawnAssets.ApplyShaderFeatures.
	float R2Unlit = 0;
	float4 R2AlbedoTint = float4( 1, 1, 1, 1 );
	float4 R2EmissiveTint = float4( 1, 1, 1, 1 );
	float4 R2AlphaEdgeFade = float4( 0, 1, 1, 0 );
	float3 R2AlphaDistanceFade = float3( 0, 1, 0 );
	float4 R2UvRotScale = float4( 1, 0, 0, 1 );
	float3 R2UvTranslate = 0;
	float4 R2Uv2RotScale = float4( 1, 0, 0, 1 );
	float3 R2Uv2Translate = 0;
	float4 R2Uv3RotScale = float4( 1, 0, 0, 1 );
	float3 R2Uv3Translate = 0;
	float4 R2SurfaceUvChannels = float4( -1, -1, -1, -1 );
	float4 R2AuxUvChannels = float4( -1, -1, -1, -1 );
	float R2EmissiveMultiply = 0;
	float R2EmissiveMultiplyUvChannel = -1;
	float R2Layered = 0;
	float R2LayeredOpacity = 0;
	float R2LayerBlendRamp = 0;
	float R2VertexTint = 0;
	float R2VertexAlpha = 0;
	float R2HasUvTransform = 1;
	float R2HasNormal = 1;
	float R2HasGloss = 1;
	float R2HasSpecular = 1;
	float R2HasOpacity = 1;
	float R2HasEmissive = 1;
	float R2HasOcclusion = 1;
	float R2HasCavity = 1;
	float R2HasRealTimeLights = 1;

	static float SkyVisibility( float3 normal, float3 direction )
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

	float3 RealTimeLights( SurfaceInput<Varyings> i, float3 normal, float2 lightmapUv )
	{
		uint2 dims = R2RealTimeLightIds.Size();
		if ( dims.x <= 1 )
			return 0;
		int2 texel = int2( lightmapUv * float2( dims ) );
		uint4 indices = (uint4)round( R2RealTimeLightIds.Load( int3( texel, 0 ) ) * 65535.0 );
		[branch]
		if ( all( indices == 65535 ) )
			return 0;
		float4 visibility = i.SampleLevel( R2RealTimeLightVisibility, lightmapUv, 0, LightmapSampler );
		float3 total = 0;
		[unroll]
		for ( int slot = 0; slot < 4; slot++ )
		{
			if ( indices[slot] != 65535 )
				total += WorldLight( indices[slot], i.Position, normal ) * visibility[slot];
		}
		return total;
	}

	static float2 TransformUv( float2 meshUv, float4 rotScale, float3 translate, float time )
	{
		return float2( dot( meshUv, rotScale.xy ), dot( meshUv, rotScale.zw ) )
			+ translate.xy * ( translate.z > 0.5 ? time : 1.0 );
	}

	float2 SampleUv( float2 meshUv, float2 fallbackUv, float channel, float time )
	{
		if ( R2HasUvTransform < 0.5 )
			return meshUv;
		if ( channel < -0.5 )
			return fallbackUv;
		if ( channel < 0.5 )
			return meshUv;
		if ( channel < 1.5 )
			return TransformUv( meshUv, R2UvRotScale, R2UvTranslate, time );
		if ( channel < 2.5 )
			return TransformUv( meshUv, R2Uv2RotScale, R2Uv2Translate, time );
		return TransformUv( meshUv, R2Uv3RotScale, R2Uv3Translate, time );
	}

	float EvaluateOpacity(
		SurfaceInput<Varyings> i,
		float2 meshUv,
		float2 uv,
		float2 colorUv,
		float4 vertexColor,
		bool sampleFullColor,
		out float4 color,
		out bool colorSampled,
		out float layerWeight,
		out bool layerWeightEvaluated )
	{
		color = float4( 1, 1, 1, 1 );
		colorSampled = false;
		layerWeight = 0;
		layerWeightEvaluated = false;

		float opacity = R2AlbedoTint.a;
		if ( R2HasOpacity > 0.5 )
			opacity *= i.Sample( Opacity, SampleUv( meshUv, uv, R2AuxUvChannels.w, i.Time ), SurfaceSampler ).r;
		if ( UseColorAlpha > 0.5 )
		{
			float4 sampled = i.Sample( Color, colorUv, SurfaceSampler );
			if ( sampleFullColor )
			{
				color = sampled;
				colorSampled = true;
			}
			opacity *= sampled.a;
		}
		if ( ( Lightmap || R2VertexColor ) && R2VertexAlpha > 0.5 )
			opacity *= vertexColor.a;
		if ( R2LayeredOpacity > 0.5 )
		{
			float layerMask = i.Sample( LayerBlend, uv, SurfaceSampler ).r;
			layerWeight = saturate( ( R2LayerBlendRamp + 1.0 ) * vertexColor.a + R2LayerBlendRamp * ( layerMask - 1.0 ) );
			layerWeightEvaluated = true;
			opacity *= 1.0 - layerWeight;
		}
		if ( R2AlphaEdgeFade.w > 0.5 || R2AlphaDistanceFade.z > 0.5 )
		{
			float3 fromCamera = i.Position - i.Camera;
			float cameraDistance = length( fromCamera );
			if ( R2AlphaEdgeFade.w > 0.5 )
			{
				float edge = max( 1.0 - abs( dot( normalize( i.Normal ), fromCamera / max( cameraDistance, 1e-4 ) ) ), 0.0 );
				opacity *= max( lerp( R2AlphaEdgeFade.y, R2AlphaEdgeFade.z, pow( edge, R2AlphaEdgeFade.x ) ), 0.0 );
			}
			if ( R2AlphaDistanceFade.z > 0.5 )
				opacity *= saturate( cameraDistance * R2AlphaDistanceFade.x + R2AlphaDistanceFade.y );
		}
		return opacity;
	}

	// Used by Borealis DepthAlphaTest (and GPU-driven prepass/shadows): skips normal/PBR/lightmap/fog work.
	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		if ( R2Hidden )
		{
			o.Opacity = 0;
			o.Coverage = 0;
			return;
		}

		float2 meshUv = i.Uv;
		float2 uv = R2HasUvTransform > 0.5 ? TransformUv( meshUv, R2UvRotScale, R2UvTranslate, i.Time ) : meshUv;
		float2 colorUv = SampleUv( meshUv, uv, R2SurfaceUvChannels.x, i.Time );
		float4 vertexColor = ( Lightmap || R2VertexColor ) ? i.Varyings.Color : float4( 1, 1, 1, 0 );

		float4 unusedColor;
		bool unusedSampled;
		float unusedLayerWeight;
		bool unusedLayerEval;
		o.Opacity = EvaluateOpacity( i, meshUv, uv, colorUv, vertexColor, false, unusedColor, unusedSampled, unusedLayerWeight, unusedLayerEval );
		o.AlphaTestReference = R2AlphaReference;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		if ( R2Hidden )
		{
			o.Opacity = 0;
			o.Coverage = 0;
			return 0;
		}

		float2 meshUv = i.Uv;
		float2 uv = R2HasUvTransform > 0.5 ? TransformUv( meshUv, R2UvRotScale, R2UvTranslate, i.Time ) : meshUv;
		float2 colorUv = SampleUv( meshUv, uv, R2SurfaceUvChannels.x, i.Time );
		float4 vertexColor = ( Lightmap || R2VertexColor ) ? i.Varyings.Color : float4( 1, 1, 1, 0 );

		float4 color;
		bool colorSampled;
		float layerWeight;
		bool layerWeightEvaluated;
		float opacity = EvaluateOpacity( i, meshUv, uv, colorUv, vertexColor, true, color, colorSampled, layerWeight, layerWeightEvaluated );
		o.Opacity = opacity;
		o.AlphaTestReference = R2AlphaReference;

		// SurfaceAlphaTest always discards below 1/255; clip first so cut-out pixels skip PBR, lightmap and lighting.
		// g_nMSAASampleCount isn't visible in surface modules, so MSAA passes keep their A2C edges for the engine's test.
		if ( AlphaTest )
			clip( opacity - 1.0 / 255.0 );

		if ( ( Translucent || Additive ) && ( R2HasEmissive < 0.5 || R2EmissiveTint.w > 0.5 ) )
			clip( opacity - 0.0001 );

		if ( !colorSampled )
			color = i.Sample( Color, colorUv, SurfaceSampler );
		if ( R2Layered > 0.5 && !layerWeightEvaluated )
		{
			float layerMask = i.Sample( LayerBlend, uv, SurfaceSampler ).r;
			layerWeight = saturate( ( R2LayerBlendRamp + 1.0 ) * vertexColor.a + R2LayerBlendRamp * ( layerMask - 1.0 ) );
		}

		float3 emissive = 0;
		if ( R2HasEmissive > 0.5 )
		{
			emissive = i.Sample( Emissive, SampleUv( meshUv, uv, R2AuxUvChannels.z, i.Time ), SurfaceSampler ).rgb * R2EmissiveTint.rgb;
			if ( R2EmissiveMultiply > 0.5 )
				emissive *= i.Sample( EmissiveMultiply, SampleUv( meshUv, uv, R2EmissiveMultiplyUvChannel, i.Time ), SurfaceSampler ).rgb;
		}
		float emissiveAlpha = R2EmissiveTint.w > 0.5 ? opacity : 1.0;

		if ( Additive )
		{
			color.rgb *= R2AlbedoTint.rgb;
			if ( R2VertexTint > 0.5 )
				color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
			float3 addColor = color.rgb * opacity + emissive * emissiveAlpha;
			if ( g_vR2FogDensity.w > 0.0 )
				addColor = R2ApplyHeightFog( addColor, i.Position, i.Camera, true );
			else if ( lighting.FogEnabled() )
			{
				float3 fogZero = lighting.VolumetricFog( lighting.Fog( 0 ) );
				addColor = lighting.VolumetricFog( lighting.Fog( addColor ) ) - fogZero;
			}
			return float4( addColor, 1.0 );
		}

		if ( R2Unlit > 0.5 )
		{
			if ( R2Layered > 0.5 )
				color.rgb = lerp( color.rgb, i.Sample( Color2, uv, SurfaceSampler ).rgb, layerWeight );
			color.rgb *= R2AlbedoTint.rgb;
			if ( R2VertexTint > 0.5 )
				color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
			float3 unlit = color.rgb;
			if ( g_vR2FogDensity.w > 0.0 )
				unlit = R2ApplyHeightFog( unlit, i.Position, i.Camera, false );
			else if ( lighting.FogEnabled() )
				unlit = lighting.VolumetricFog( lighting.Fog( unlit ) );
			if ( Translucent )
				return float4( unlit * opacity + emissive * emissiveAlpha, opacity );
			return float4( unlit + emissive, 1.0 );
		}

		bool hasNormal = R2HasNormal > 0.5;
		float2 xy = hasNormal ? i.Sample( Normal, SampleUv( meshUv, uv, R2SurfaceUvChannels.y, i.Time ), SurfaceSampler ).rg * 2.0 - 1.0 : float2( 0, 0 );
		float gloss = R2HasGloss > 0.5 ? i.Sample( Gloss, SampleUv( meshUv, uv, R2SurfaceUvChannels.z, i.Time ), AuxSampler ).r : 0.3;
		float3 specular = R2HasSpecular > 0.5 ? i.Sample( Specular, SampleUv( meshUv, uv, R2SurfaceUvChannels.w, i.Time ), AuxSampler ).rgb : float3( 0.04, 0.04, 0.04 );
		if ( R2Layered > 0.5 )
		{
			float3 color2 = i.Sample( Color2, uv, SurfaceSampler ).rgb;
			float2 xy2 = i.Sample( Normal2, uv, SurfaceSampler ).rg * 2.0 - 1.0;
			float gloss2 = i.Sample( Gloss2, uv, AuxSampler ).r;
			float3 specular2 = i.Sample( Specular2, uv, AuxSampler ).rgb;
			color.rgb = lerp( color.rgb, color2, layerWeight );
			xy = lerp( xy, xy2, layerWeight );
			gloss = lerp( gloss, gloss2, layerWeight );
			specular = lerp( specular, specular2, layerWeight );
			hasNormal = true;
		}
		color.rgb *= R2AlbedoTint.rgb;
		if ( R2VertexTint > 0.5 )
			color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
		float occlusion = R2HasOcclusion > 0.5 ? i.Sample( Occlusion, SampleUv( meshUv, uv, R2AuxUvChannels.x, i.Time ), AuxSampler ).r : 1.0;
		float cavity = R2HasCavity > 0.5 ? i.Sample( Cavity, SampleUv( meshUv, uv, R2AuxUvChannels.y, i.Time ), AuxSampler ).r : 1.0;

		o.Albedo = color.rgb;
		o.Normal = hasNormal
			? TransformNormal( float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) ), i.Normal, i.TangentU, i.TangentV )
			: normalize( i.Normal );
		o.Roughness = saturate( 1.0 - gloss );
		o.Metalness = saturate( max( specular.r, max( specular.g, specular.b ) ) );
		o.AmbientOcclusion = occlusion;
		o.Emission = emissive;

		float3 indirect = 0;
		float3 realTimeDiffuse = 0;
		if ( Lightmap )
		{
			float4 baked = i.Sample( LightmapColor, i.Uv2, LightmapSampler );
			float3 direction = i.Sample( LightmapDirection, i.Uv2, LightmapSampler ).rgb * 2.007874 - 1.0;
			indirect = ( baked.rgb * ( baked.a * 3.984375 + 0.015625 ) * saturate( dot( o.Normal, normalize( i.Normal ) ) )
				+ SkyLightColor * SkyVisibility( o.Normal, direction ) ) * LightmapScale;
			if ( R2HasRealTimeLights > 0.5 )
				realTimeDiffuse = RealTimeLights( i, o.Normal, i.Uv2 ) * LightmapScale;
		}

		if ( !AlphaTest )
			o = lighting.ApplyDecals( o );

		// Specular-gloss shading: preserve authored _spc F0 on dielectrics and apply _cav to reflections.
		SurfaceLight light = lighting.LightMaterialWithSpecular( o, saturate( specular ) );
		float3 indirectDiffuse = Lightmap ? indirect : light.IndirectDiffuse;
		float3 directDiffuse = light.Diffuse * lerp( 1.0, light.DiffuseOcclusion, light.DirectDiffuseOcclusion );
		// ISurface lighting applies the metalness energy split in DiffuseColor; multiplying by raw albedo over-brightens metals.
		float3 diffuse = ( directDiffuse + indirectDiffuse * light.DiffuseOcclusion + realTimeDiffuse ) * light.DiffuseColor;
		float3 spec = ( light.Specular * lerp( 1.0, light.SpecularOcclusion, light.DirectSpecularOcclusion )
			+ light.IndirectSpecular * light.SpecularOcclusion ) * cavity;

		if ( Translucent )
		{
			float3 emitted = o.Emission * emissiveAlpha;
			if ( g_vR2FogDensity.w > 0.0 )
			{
				float4 fog = R2ComputeHeightFog( i.Position, i.Camera );
				float transmittance = 1.0 - fog.a;
				diffuse = lerp( diffuse, fog.rgb, fog.a ) * opacity;
				emitted *= transmittance;
				spec *= transmittance;
			}
			else if ( lighting.FogEnabled() )
			{
				float3 fogZero = lighting.VolumetricFog( lighting.Fog( 0 ) );
				diffuse = lighting.VolumetricFog( lighting.Fog( diffuse ) ) * opacity;
				emitted = lighting.VolumetricFog( lighting.Fog( emitted ) ) - fogZero;
				spec = lighting.VolumetricFog( lighting.Fog( spec ) ) - fogZero;
			}
			else
			{
				diffuse *= opacity;
			}
			return float4( diffuse + emitted + spec, opacity );
		}

		float3 finalColor = diffuse + o.Emission + spec;
		if ( g_vR2FogDensity.w > 0.0 )
			finalColor = R2ApplyHeightFog( finalColor, i.Position, i.Camera, false );
		else if ( lighting.FogEnabled() )
			finalColor = lighting.VolumetricFog( lighting.Fog( finalColor ) );
		return float4( finalColor, opacity );
	}
}

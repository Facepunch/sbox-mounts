// Titanfall 2 (RTech) liquid water migrated to Borealis ISurface:
// dual-layer BC5 normals, depth absorption, refraction, SSR, Fresnel reflections and height fog.
import sbox.surface.v1;
#include "r2_height_fog.hlsl"

public struct R2WaterVertexColor
{
	public float4 Color : COLOR0;
}

[Translucent, NoDepthWrite, Blend( BlendMode.Premultiplied ),
	ShaderFlag( "translucent" ), ShaderFlag( "bWantsFBCopyTexture" ), ShaderFlag( "DoNotCastShadows" ),
	VertexLayout( VertexLayout.Standard ), Stream( Stream.Color )]
public struct R2Water : ISurface
{
	typealias Varyings = R2WaterVertexColor;

	static const float WaterRoughness = 0.02;
	static const float3 WaterSpecularF0 = float3( 0.02037, 0.02037, 0.02037 );

	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, ParameterKey( "R2_VertexAlpha" )] bool R2VertexAlpha;

	[Engine( EngineResource.FrameBufferCopy )] Texture2D FrameBufferCopy;

	[Sampler( Filter.Anisotropic, Address.Wrap, 4 )] SamplerState SurfaceSampler;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState ClampSampler;

	[ParameterKey( "Normal" )] Texture2D Normal;
	[ParameterKey( "Normal2" )] Texture2D Normal2;
	[ParameterKey( "Color" ), Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;

	float3 R2NormalTransformU = float3( 1.0, 0.0, 0.0 );
	float3 R2NormalTransformV = float3( 0.0, 1.0, 0.0 );
	float4 R2NormalLayerScroll = float4( 0.0, 0.0, 0.0, 0.0 );
	float3 R2RefractTint = float3( 1.0, 1.0, 1.0 );
	float3 R2ReflectTint = float3( 1.0, 1.0, 1.0 );
	float3 R2WaterColor = float3( 0.025, 0.068, 0.075 );
	float R2Alpha = 1.0;
	float R2RefractAmount = 0.03;
	float R2ReflectAmount = 0.92;
	float R2HasNormal2 = 0.0;
	float R2HasColor = 0.0;
	float R2WaterAbsorption = 0.0;

	float2 ComputeWaterUv( float2 meshUv )
	{
		float3 coord = float3( meshUv, 1.0 );
		return float2( dot( coord, R2NormalTransformU ), dot( coord, R2NormalTransformV ) );
	}

	float3 SampleWaterNormalTs( SurfaceInput<R2WaterVertexColor> i, float2 uv )
	{
		float2 xy1 = i.Sample( Normal, uv + R2NormalLayerScroll.xy * i.Time, SurfaceSampler ).rg * 2.0 - 1.0;
		float3 normalTs = normalize( float3( xy1, sqrt( saturate( 1.0 - dot( xy1, xy1 ) ) ) ) );
		if ( R2HasNormal2 > 0.5 )
		{
			float2 xy2 = i.Sample( Normal2, uv + R2NormalLayerScroll.zw * i.Time, SurfaceSampler ).rg * 2.0 - 1.0;
			float z2 = sqrt( saturate( 1.0 - dot( xy2, xy2 ) ) );
			normalTs = normalize( float3( normalTs.xy + xy2, normalTs.z * z2 ) );
		}
		return normalTs;
	}

	float SceneViewDepth<L : ISurfaceLighting>( SurfaceInput<R2WaterVertexColor> i, L lighting, float2 pixel )
	{
		if ( i.Skybox )
			return i.FarPlane;
		float2 minPixel = i.ViewportOffset;
		float2 maxPixel = i.ViewportOffset + i.ViewportSize - 1.0;
		float3 scenePos = lighting.ScenePosition( clamp( pixel, minPixel, maxPixel ) );
		return max( dot( scenePos - i.Camera, i.CameraDirection ), 0.0 );
	}

	float3 SampleScene( SurfaceInput<R2WaterVertexColor> i, float2 pixel )
	{
		float2 uv = saturate( ( pixel - i.ViewportOffset ) / i.ViewportSize ) * i.FrameBufferUvScale;
		return FrameBufferCopy.SampleLevel( ClampSampler, uv, 0 ).rgb;
	}

	public void Evaluate( SurfaceInput<R2WaterVertexColor> i, inout SurfaceOutput o )
	{
		float2 uv = ComputeWaterUv( i.Uv );
		float3 normalTs = SampleWaterNormalTs( i, uv );
		o.Normal = TransformNormal( normalTs, normalize( i.Normal ), i.TangentU, i.TangentV );
		o.Roughness = WaterRoughness;
		o.Metalness = 0.0;
		o.AmbientOcclusion = 1.0;
		float alpha = saturate( R2Alpha );
		if ( R2VertexAlpha )
			alpha *= saturate( i.Varyings.Color.a );
		o.Opacity = alpha;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<R2WaterVertexColor> i, L lighting, inout SurfaceOutput o )
	{
		float2 uv = ComputeWaterUv( i.Uv );
		float3 normalTs = SampleWaterNormalTs( i, uv );
		float3 geomNormalWs = normalize( i.Normal );
		float3 normalWs = TransformNormal( normalTs, geomNormalWs, i.TangentU, i.TangentV );

		float alpha = saturate( R2Alpha );
		if ( R2VertexAlpha )
			alpha *= saturate( i.Varyings.Color.a );

		float3 perturbation = lighting.WorldToView( normalTs.x * normalize( i.TangentU ) - normalTs.y * normalize( i.TangentV ) );
		float2 offset = float2( perturbation.x, -perturbation.y ) * R2RefractAmount * alpha;
		float2 distortedPosition = i.ScreenPosition.xy + offset * i.ViewportSize;
		float surfaceDepth = max( dot( i.Position - i.Camera, i.CameraDirection ), 0.0 );
		float sceneDepth = SceneViewDepth( i, lighting, distortedPosition );
		if ( sceneDepth < surfaceDepth )
		{
			distortedPosition = i.ScreenPosition.xy;
			sceneDepth = SceneViewDepth( i, lighting, distortedPosition );
		}

		float3 scene = SampleScene( i, distortedPosition );
		float3 tint = R2RefractTint;
		if ( R2HasColor > 0.5 )
			tint *= i.Sample( Color, uv, SurfaceSampler ).rgb;

		bool useR2Fog = g_vR2FogDensity.w > 0.0;
		float4 r2Fog = useR2Fog ? R2ComputeHeightFog( i.Position, i.Camera ) : float4( 0.0, 0.0, 0.0, 0.0 );

		float3 color = scene * tint;
		float3 waterSpecular = 0.0;
		if ( R2WaterAbsorption > 0.0 )
		{
			float rawDepth = max( sceneDepth - surfaceDepth, 0.0 );
			float absorption = 1.0 - exp( -rawDepth * R2WaterAbsorption );
			// Keep the authored albedo intact; depth changes the scene-to-body blend, not the texture itself.
			float3 waterAlbedo = R2HasColor > 0.5 ? tint : R2WaterColor;
			float3 shallowTint = lerp( float3( 1.0, 1.0, 1.0 ), waterAlbedo, 0.35 );

			LightLayer layer = {};
			layer.Normal = normalWs;
			layer.DiffuseNormal = normalWs;
			layer.Roughness = float2( WaterRoughness, WaterRoughness );
			layer.SpecularColor = WaterSpecularF0;
			layer.Direct = true;
			layer.Indirect = false;
			LayerLight waterLighting = lighting.Light( layer );

			float3 litWaterColor = waterAlbedo * ( 0.45 + waterLighting.Diffuse );
			if ( useR2Fog )
				litWaterColor = lerp( litWaterColor, r2Fog.rgb, r2Fog.a );
			else if ( lighting.FogEnabled() )
				litWaterColor = lighting.VolumetricFog( lighting.Fog( litWaterColor ) );

			color = lerp( scene * shallowTint, litWaterColor, saturate( 0.18 + 0.77 * absorption ) );
			waterSpecular = waterLighting.Specular;
			if ( !R2VertexAlpha )
				// Feather ultra-shallow shoreline contacts (0..2u) when no vertex alpha is authored.
				alpha *= saturate( rawDepth * 0.5 );
		}
		else if ( useR2Fog )
		{
			color += r2Fog.rgb * r2Fog.a * ( 1.0 - tint );
		}
		else if ( lighting.FogEnabled() )
		{
			color += lighting.VolumetricFog( lighting.Fog( 0.0 ) ) * ( 1.0 - tint );
		}

		float3 view = normalize( i.Camera - i.Position );
		float fresnel = 0.02 + 0.98 * pow( 1.0 - saturate( dot( view, normalWs ) ), 5.0 );
		float3 reflection = lighting.Environment( normalWs, WaterRoughness );
		if ( R2WaterAbsorption > 0.0 )
		{
			float4 ssr = lighting.ScreenReflection( WaterRoughness );
			reflection = lerp( reflection, ssr.rgb, saturate( ssr.a ) );
		}
		reflection *= R2ReflectTint;

		if ( useR2Fog )
		{
			reflection = lerp( reflection, r2Fog.rgb, r2Fog.a );
			waterSpecular *= 1.0 - r2Fog.a;
		}
		else if ( lighting.FogEnabled() )
		{
			reflection = lighting.VolumetricFog( lighting.Fog( reflection ) );
			waterSpecular = lighting.VolumetricFog( lighting.Fog( waterSpecular ) ) - lighting.VolumetricFog( lighting.Fog( 0.0 ) );
		}

		color = lerp( color, reflection, saturate( fresnel * R2ReflectAmount ) ) + waterSpecular;

		o.Normal = normalWs;
		o.Roughness = WaterRoughness;
		o.Opacity = alpha;
		return float4( color * alpha, alpha );
	}
}

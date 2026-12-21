import sbox.surface.v1;
#include "anisotropic_gloss.slangh"
#include "sbox/classes/fog.slangh"
#include "surface_layers.slangh"
#include "environment_brdf.slangh"
#include "sbox/classes/env_map.slangh"
#include "sbox/lighting.slangh"

SamplerState WrapUClampV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( CLAMP ); >;
SamplerState MirrorUWrapV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( MIRROR ); AddressV( WRAP ); >;
SamplerState WrapUBorderV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( BORDER ); >;

public struct ComplexUvs
{
	public float2 LightmapUv : TEXCOORD3;
	public float2 Primary;
	public float2 DetailUv : TEXCOORD1;
	public float4 Tint : COLOR0;
	public float HasColor : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Standard ), Stream( Stream.SecondaryUv ), StreamWhen( Stream.Color, PaintVertexColors ),
	ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "IgnoreFaceNormalsForLighting", "IgnoreFaceNormalsForLighting" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" ), DepthBias( 250, 0.5 )]
public struct ComplexSurface : ISurface
{
	typealias Varyings = ComplexUvs;

	int TextureAddressModeU;
	int TextureAddressModeV;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	[Sampler( Filter.Anisotropic, Address.Border, 8 )] SamplerState BorderSampler;
	[Srgb, Opacity] Texture2D Color;
	Texture2D EnvironmentBrdf;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState BrdfSampler;
	[Feature, DepthBias, ParameterKey( "DepthBias" )] bool UseDepthBias;
	[Feature] bool EnvironmentBrdfLookup;
	Texture2D Normal;
	[Srgb( false )] Texture2D AnisoGloss;
	[Feature] bool AnisotropicGloss;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[ParameterKey( "Metalness" )] Texture2D MetalnessMap;
	[Srgb] Texture2D Decal;
	[Srgb] Texture2D SelfIllumMask;
	[Srgb] Texture2D TransmissiveColor;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState TransmissionSampler;
	Texture2D Detail;
	Texture2D NormalDetail;
	Texture2D DetailMask;

	[Feature] bool SecondaryUv;
	[Feature] bool PaintVertexColors;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature] bool MetalnessTexture;
	[Feature] bool DecalTexture;
	[Feature, ParameterKey( "DecalBlendMode" )] bool MultiplyDecal;
	[Feature] bool Unlit;
	[Feature] bool SelfIllum;
	[Feature] bool TransmissiveBackfaceNdotl;
	[Feature] bool UseAlbedoForTransmissive;
	[Feature] bool DisableTransmissiveShadows;
	[Feature, ParameterKey( "DetailTexture" ), Range( 0, 4 )] int DetailMode;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool IgnoreFaceNormalsForLighting;
	[Feature] bool DoNotCastShadows;

	bool UseSecondaryUvForTintMask;
	bool UseSecondaryUvForAmbientOcclusion = true;
	bool UseSecondaryUvForDecal = true;
	bool UseSecondaryUvForDetailTexture = true;
	bool UseSecondaryUvForDetailMask = true;
	bool UseSecondaryUvForSelfIllum;
	bool FogEnabled = true;

	[Feature] bool TextureAnimation;
	[Feature, Range( 0, 2 )] int TextureAnimationMode;
	float2 AnimationGrid = 1;
	int NumAnimationCells = 1;
	float AnimationTimePerFrame = 0.1;
	float AnimationTimeOffset;
	float AnimationFrame;

	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float Metalness;
	float AmbientOcclusionDirectDiffuse;
	float AmbientOcclusionDirectSpecular;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	float OpacityScale = 1;
	float FadeExponent = 1;

	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailBlendFactor = 1;
	float DetailBlendToFull;
	float DetailNormalStrength = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 SelfIllumScrollSpeed;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumScale = 1;
	float SelfIllumBrightness;

	float2 LayerUv( float2 primary, float2 secondary, bool useSecondary )
	{
		return SecondaryUv && useSecondary ? secondary : primary;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( !PaintVertexColors || values.HasColor == 0 ) values.Tint = 1;
		float2 uv = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation ) + TexCoordCenter + TexCoordOffset;
		if ( TextureAnimation )
			uv = AnimatedTextureUv( uv, AnimationGrid, NumAnimationCells, TextureAnimationMode, AnimationFrame, v.Time + AnimationTimeOffset, AnimationTimePerFrame );
		values.Primary = uv + TexCoordScrollSpeed * v.Time;
		if ( DetailMode > 0 )
		{
			float2 detailUv = LayerUv( v.Uv, values.DetailUv, UseSecondaryUvForDetailTexture );
			values.DetailUv = DetailTextureUv( detailUv, DetailTexCoordScale, DetailTexCoordRotation, DetailTexCoordOffset );
		}
	}

	void ReadMaterial( SurfaceInput<Varyings> i, inout SurfaceOutput o, out float2 roughness )
	{
		if ( TextureAddressModeU == 0 && TextureAddressModeV == 0 )
			EvaluateMaterial( i, o, roughness, g_MaterialFiltering );
		else if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateMaterial( i, o, roughness, ClampSampler );
		else if ( TextureAddressModeU == 0 && TextureAddressModeV == 2 )
			EvaluateMaterial( i, o, roughness, WrapUClampV );
		else if ( TextureAddressModeU == 1 && TextureAddressModeV == 0 )
			EvaluateMaterial( i, o, roughness, MirrorUWrapV );
		else if ( TextureAddressModeU == 0 && TextureAddressModeV == 3 )
			EvaluateMaterial( i, o, roughness, WrapUBorderV );
		else if ( TextureAddressModeU == 3 && TextureAddressModeV == 3 )
			EvaluateMaterial( i, o, roughness, BorderSampler );
		else
			EvaluateMaterial( i, o, roughness, g_MaterialFiltering );
	}

	void EvaluateMaterial( SurfaceInput<Varyings> i, inout SurfaceOutput o, out float2 roughness, SamplerState filtering )
	{
		float2 uv = i.Varyings.Primary;
		float4 color = i.Sample( Color, uv, filtering );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount ) * i.Varyings.Tint.rgb;
		float mask = UseTintMask ? i.Sample( TintMask, LayerUv( uv, i.Uv2, UseSecondaryUvForTintMask ), filtering ).r : 1;
		o.Albedo = color.rgb * lerp( 1, tint, mask );

		float3 packed = i.Sample( Normal, uv, filtering ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		roughness = AnisotropicGloss ? i.Sample( AnisoGloss, uv, filtering ).rg : packed.bb;
		o.Roughness = dot( roughness, float2( 0.5 ) );
		o.Metalness = MetalnessTexture ? ( AlphaTest || Translucent ? i.Sample( MetalnessMap, uv, filtering ).g : color.a ) : Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, LayerUv( uv, i.Uv2, UseSecondaryUvForAmbientOcclusion ), filtering ).r;
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;

		if ( DetailMode > 0 )
		{
			float2 detailUv = i.Varyings.DetailUv;
			float weight = max( i.Sample( DetailMask, LayerUv( uv, i.Uv2, UseSecondaryUvForDetailMask ) ).r, DetailBlendToFull ) * DetailBlendFactor;
			if ( DetailMode == 1 ) o.Albedo *= lerp( 1, i.Sample( Detail, detailUv ).rgb * 1.9922, weight );
			if ( DetailMode == 2 || DetailMode == 4 )
			{
				o.Albedo = OverlayDetail( o.Albedo, i.Sample( Detail, detailUv ).rgb, weight );
			}
			if ( DetailMode >= 3 )
			{
				float3 detailNormal = i.NormalFromHemiOctahedron( i.Sample( NormalDetail, detailUv ).rg );
				o.Normal = BlendDetailNormal( o.Normal, i.Normal, detailNormal, weight * DetailNormalStrength );
			}
		}

		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );

		if ( DecalTexture )
		{
			float4 decal = i.Sample( Decal, LayerUv( uv, i.Uv2, UseSecondaryUvForDecal ) );
			o.Albedo = BlendDecal( o.Albedo, decal, MultiplyDecal );
		}
		if ( SelfIllum )
		{
			float2 illumUv = LayerUv( uv, i.Uv2, UseSecondaryUvForSelfIllum ) + frac( SelfIllumScrollSpeed * i.Time );
			o.Emission = i.Sample( SelfIllumMask, illumUv, filtering ).rgb * exp2( SelfIllumBrightness ) * saturate( SelfIllumScale )
				* SrgbGammaToLinear( SelfIllumTint ) * lerp( 1, o.Albedo, SelfIllumAlbedoFactor );
		}
		if ( TransmissiveBackfaceNdotl )
		{
			o.Transmission = UseAlbedoForTransmissive ? o.Albedo : i.Sample( TransmissiveColor, uv, TransmissionSampler ).rgb * tint;
		}
		o.Opacity = pow( i.VertexTint.a * i.Varyings.Tint.a, FadeExponent ) * ( AlphaTest || Translucent ? color.a : 1 );
		if ( Translucent ) o.Opacity *= OpacityScale;
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;
		o.Unlit = Unlit;
		o.Additive = AdditiveBlend;
		o.Fog = FogEnabled;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 roughness;
		ReadMaterial( i, o, roughness );
	}

	void ApplyEnvironmentReflection( SurfaceInput<Varyings> i, SurfaceOutput o, inout SurfaceLight light, float3 reflectionNormal )
	{
		float roughness = dot( light.Roughness, float2( 0.5 ) );
		float smoothness = saturate( 1 - roughness * roughness );
		float3 ray = normalize( lerp( reflectionNormal, reflect( -i.View, reflectionNormal ), smoothness * (sqrt( smoothness ) + roughness * roughness) ) );
		float coverage = 0.01;
		float3 radiance = 0;
		float4 irradianceSH = 0;
		ClusterRange probes = Cluster::Query( ClusterItemType_EnvMap, i.ScreenPosition );
		ClusterForEach( probes )
		{
			uint index = probes.Item;
			float4x3 worldToLocal = EnvMapWorldToLocal( index );
			float3 position = mul( float4( i.Position, 1 ), worldToLocal );
			EnvMapBlend blend = EnvMapBlend::At( index, position );
			if ( !blend.Reaches() ) continue;

			float weight = (1 - coverage) * smoothstep( 0, 1, blend.Coverage() );
			float3 direction = normalize( mul( float4( ray, 0 ), worldToLocal ) );
			float3 projected = CubeMapProjection( direction, position, index );
			float3 lookupDirection = lerp( projected, direction, roughness );
			radiance += weight * EnvMapColor( index ) * ClusterEnvMapTexture( index ).SampleLevel( g_sTrilinearWrap, lookupDirection, 5 * sqrt( roughness ) ).rgb;
			irradianceSH += weight * EnvMapNormalizationSH( index );
			coverage += weight;
			if ( coverage > 0.99 ) break;
		}

		float measured = dot( float4( o.Normal, 1 ), irradianceSH / coverage );
		float target = dot( light.IndirectDiffuse, float3( 0.2125, 0.7154, 0.0721 ) );
		float normalization = measured > 0 ? saturate( target / measured ) : 1;
		float3 factor = EnvironmentReflectionFactor( EnvironmentBrdf, BrdfSampler, roughness, dot( o.Normal, i.View ), light.SpecularColor );
		light.IndirectDiffuse *= 1 - factor;
		light.IndirectSpecular = radiance / coverage * normalization * factor;
	}

	float3 TransmittedLight( SurfaceInput<Varyings> i, SurfaceOutput o )
	{
		bool lightmapped = LightmappedLight::UsesLightmaps();
		float3 geometricNormal = DontFlipBackfaceNormals && !i.FrontFace ? -i.Normal : i.Normal;
		float3 normal = lightmapped ? geometricNormal : o.Normal;
		float2 lightmapUv = i.Varyings.LightmapUv * g_vLightmapUvScale.xy;
		uint directAndBaked = Light::Count( i.ScreenPosition );
		uint count = Light::CountAll( i.ScreenPosition );
		float3 transmitted = 0;
		for ( uint k = 0; k < count; ++k )
		{
			Light light = Light::From( i.Position, i.ScreenPosition, k, lightmapUv, i.Normal );
			// The standard surface combiner uses thin transmission for local and indexed lights on models.
			float strength = k < directAndBaked ? 0.1 : 1;
			if ( lightmapped )
				strength = DisableTransmissiveShadows && light.LightData.Type == LightType::LightTypeDirectional ? 1 : light.Visibility;
			transmitted += light.Color * ( saturate( -dot( normal, light.Direction ) ) * light.Attenuation * strength );
		}
		return o.Transmission * transmitted;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float2 roughness;
		ReadMaterial( i, o, roughness );
#if PROGRAM == VFX_PROGRAM_PS
		if ( AnisotropicGloss ) ApplyDirectionalDecals( i.Position, i.ScreenPosition, o, roughness );
		else
#endif
			o = lighting.ApplyDecals( o );
		if ( !AlphaTest && !Translucent && !AdditiveBlend && i.VertexTint.a < 1 && g_nMSAASampleCount == 1 )
			OpaqueFadeDepth( (o.Opacity + 0.5 + 1.0 / 255.0) * 0.5, i.ScreenPosition.xy );

		float3 color = o.Albedo * (1 - o.Metalness) + o.Emission;
		if ( !o.Unlit )
		{
			SurfaceLight light;
			float3 reflectionNormal = o.Normal;
#if PROGRAM == VFX_PROGRAM_PS
			if ( AnisotropicGloss )
			{
				light = LightDirectionalGloss( i, o, lerp( 0.04, o.Albedo, o.Metalness ), roughness, i.TangentV, false );
				float widest = max( roughness.x, roughness.y );
				if ( EnvironmentBrdfLookup && widest > 0 && roughness.x != roughness.y )
				{
					float3 axis = roughness.x < roughness.y ? normalize( cross( i.TangentV, o.Normal ) ) : normalize( cross( o.Normal, i.TangentU ) );
					float3 bent = cross( cross( i.View, axis ), axis );
					if ( dot( bent, bent ) > 0 )
						reflectionNormal = normalize( lerp( o.Normal, normalize( bent ), 0.5 * (1 - min( roughness.x, roughness.y ) / widest) ) );
				}
			}
			else
#endif
				light = lighting.LightMaterial( o );
			if ( EnvironmentBrdfLookup ) ApplyEnvironmentReflection( i, o, light, reflectionNormal );
			color = light.Color( o );
			if ( TransmissiveBackfaceNdotl ) color += TransmittedLight( i, o );
		}

		if ( o.Fog && lighting.FogEnabled() )
		{
			if ( o.Additive ) return float4( color, o.Opacity * Fog::Transmittance( i.Position, i.ScreenPosition.xy ) );
			color = lighting.VolumetricFog( lighting.Fog( color ) );
		}
		return float4( color, o.Opacity );
	}
}

import sbox.surface.v1;
#include "sbox/classes/light.slangh"
#include "sbox/procedural.slangh"

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagIf( "alphatest", "Cutout || EnableDissolve" ),
	ShaderFlagIf( "DoNotCastShadows", "DoNotCastShadows" ),
	ShaderFlagIf( "renderbackfaces", "Backfaces" ),
	ShaderFlagIf( "translucent", "Translucent || Additive || EnableCloak" ),
	ShaderFlagIf( "bWantsFBCopyTexture", "EnableCloak" )]
public struct Hero : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D Masks1;
	Texture2D Masks2;
	Texture2D FresnelWarp;
	[ParameterKey( "SpecularWarp" )] Texture2D SpecularWarpMap;
	[ParameterKey( "DiffuseWarp" )] Texture2D DiffuseWarpMap;
	[Srgb] TextureCube CubeMap;
	Texture2D CubeMapSeparateMask;
	[Srgb, ParameterKey( "Detail" )] Texture2D PrimaryDetail;
	[Srgb] Texture2D Detail2;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState g_WarpSampler;

	[Sampler( Filter.Anisotropic, Address.Clamp )] SamplerState g_ColorClampSampler;

	[Feature] bool ClampColorTexture;
	[Feature, ParameterKey( "AlphaAnglePower" )] bool HasAlphaAnglePower;
	[Feature, ParameterKey( "Masks_1" )] bool HasMasks1;
	[Feature, ParameterKey( "Masks_2" )] bool HasMasks2;
	[Feature, ParameterKey( "Detail" ), Options( "None | Add | Add Self Illum | Mod2X | Legacy" ), Range( 0, 4 )] int DetailMode;
	[Feature, ParameterKey( "Detail_2" ), Options( "None | Add | Add Self Illum" ), Range( 0, 2 )] int Detail2Mode;
	[Feature, ParameterKey( "SpecularCubeMap" )] bool HasCubeMap;
	[Feature] bool MaskCubeMapByMetalness;
	[Feature] bool MaskCubeMapBySeparateMask;
	[Feature] bool DiffuseWarp;
	[Feature] bool SpecularWarp;
	[ParameterKey( "DiffuseWarpApplyShadowsAfterWarp" )] bool ShadowsAfterWarp;
	[ParameterKey( "DiffuseWarpMaskSelectsWarpTopOrBottom" )] bool MaskSelectsWarpRow = true;
	float DiffuseWarpBlendToFull;
	[Feature, ParameterKey( "TintSelfIlum" )] bool TintSelfIllum;
	[Feature] bool ColorTintAffectsLighting;
	[Feature] bool SeparateNormalTransform;
	[Feature] bool SeparateAlphaTransform;
	[Feature, ParameterKey( "AlphaTest" ), AlphaTest] bool Cutout;
	[Feature, ParameterKey( "Translucent" ), Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, ParameterKey( "AdditiveBlend" ), Blend( BlendMode.Additive )] bool Additive;
	[Feature, ParameterKey( "RenderBackfaces" ), TwoSided] bool Backfaces;
	[Feature] bool DoNotCastShadows;

	[Feature, Blend( BlendMode.Alpha )] bool EnableCloak;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D CloakBackground;
	float MaterialCloakFactor;
	float CloakIntensity = 0.85;
	float CloakRefractAmount = 0.1;
	float CloakBlurAmount = 0.005;
	float3 CloakColorTint = float3( 1, 1, 1 );

	float2 TexCoordScale = float2( 1, 1 );
	float2 TexCoordOffset;
	float TexCoordRotation;
	float2 DetailTexCoordScale = float2( 1, 1 );
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float3 Detail1ColorTint = float3( 1, 1, 1 );
	float2 Detail2TexCoordScale = float2( 1, 1 );
	float2 Detail2TexCoordOffset;
	float3 Detail2ColorTint = float3( 1, 1, 1 );
	float Detail2BlendFactor;
	float2 NormalTexCoordScale = float2( 1, 1 );
	float2 NormalTexCoordOffset;
	float NormalTexCoordRotation;
	float2 AlphaTexCoordScale = float2( 1, 1 );
	float2 AlphaTexCoordOffset;
	float AlphaTexCoordRotation;
	float DiffuseModulationAmount = 1;
	float FresnelModulatesAlpha;
	float AlphaAnglePower = 1;
	float AmbientScale = 1;
	float IlluminationScale = 1;
	float WorldIlluminationScale = 1;
	float OverbrightFactor = 1;
	float3 GlowColor = float3( 1, 1, 1 );
	float GlowAmount;
	// A live dissolve needs the material pixel shader in the depth pass, including on opaque heroes.
	[Feature, Options( "Off | On" ), Range( 0, 1 ), AlphaTestMap( true )] int EnableDissolve;
	float DissolveAmount;
	float DissolveScale = 30;
	float DissolveEdgeWidth = 0.05;
	float3 DissolveEdgeColor = float3( 1, 0.1, 0 );
	float EnvMapBlendToFull;
	float DetailBlendFactor = 1;
	float DetailBlendToFull;
	float SpecularExponent = 32;
	float SpecularScale = 1;
	float CubeMapScalar = 1;
	float3 SpecularColor = 1;
	float ReflectionsTintByBaseBlendToNone;
	float SpecularBlendToFull;
	float SpecularExponentBlendToFull;
	float MetalnessBlendToFull;
	float SelfIllumBlendToFull;
	float RimLightScale = 1;
	float3 RimLightColor = float3( 1, 1, 1 );
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;

	// Scale each texture axis after rotating about the centre of the tile.
	static SurfaceInput TransformUv( SurfaceInput i, float2 scale, float rotation, float2 offset )
	{
		float angle = radians( rotation );
		float sine, cosine;
		sincos( angle, sine, cosine );
		float2x2 basis = float2x2( scale.x * cosine, -scale.x * sine, scale.y * sine, scale.y * cosine );
		i.Uv = mul( basis, i.Uv - 0.5 ) + 0.5 + offset;
		i.UvDdx = mul( basis, i.UvDdx );
		i.UvDdy = mul( basis, i.UvDdy );
		return i;
	}

	float4 SampleColor( SurfaceInput i )
	{
		return ClampColorTexture ? i.Sample( Color, i.Uv, g_ColorClampSampler ) : i.Sample( Color, i.Uv );
	}

	void ReadSurface( SurfaceInput i, inout SurfaceOutput o, out float3 specularTint, out float3 ramp, out float dissolveEdge )
	{
		SurfaceInput baseInput = TransformUv( i, TexCoordScale, TexCoordRotation, TexCoordOffset );
		float4 color = SampleColor( baseInput );
		float4 masks1 = HasMasks1 ? baseInput.Sample( Masks1, baseInput.Uv ) : float4( 0, 0, 0, 0 );
		float4 masks2 = HasMasks2 ? baseInput.Sample( Masks2, baseInput.Uv ) : float4( 0, 0, 0, 0 );
		float3 albedo = color.rgb;
		float glow = max( masks1.a, SelfIllumBlendToFull );
		if ( DetailMode > 0 )
		{
			float weight = max( masks1.r, DetailBlendToFull ) * DetailBlendFactor;
			SurfaceInput detailInput = TransformUv( i, DetailTexCoordScale, DetailTexCoordRotation, DetailTexCoordOffset );
			float4 detail = detailInput.Sample( PrimaryDetail, detailInput.Uv );
			float3 tinted = Detail1ColorTint * detail.rgb;
			if ( DetailMode == 1 || DetailMode == 2 )
				albedo += tinted * weight;
			else
				albedo *= lerp( 1.0, 2.0 * tinted, weight );
			if ( DetailMode == 2 ) glow = saturate( glow + detail.a * weight );
		}
		if ( Detail2Mode > 0 )
		{
			float2 uv = i.Uv * Detail2TexCoordScale + Detail2TexCoordOffset;
			float4 detail = i.SampleGrad( Detail2, uv, i.UvDdx * Detail2TexCoordScale, i.UvDdy * Detail2TexCoordScale );
			float coverage = detail.a * Detail2BlendFactor;
			albedo += Detail2ColorTint * detail.rgb * ( Detail2Mode == 1 ? coverage : Detail2BlendFactor );
			if ( Detail2Mode == 2 ) glow = saturate( glow + coverage );
		}

		SurfaceInput normalInput = SeparateNormalTransform ? TransformUv( i, NormalTexCoordScale, NormalTexCoordRotation, NormalTexCoordOffset ) : baseInput;
		float3 normalTs = ComputeNormalFromRGTexture( normalInput.Sample( Normal, normalInput.Uv ).ag );
		o.Normal = TransformNormal( normalTs, i.Normal, i.TangentU, i.TangentV );
		float facing = saturate( dot( o.Normal, i.View ) );
		float3 warp = i.SampleLevel( FresnelWarp, float2( facing, 0.5 ), 0, g_WarpSampler ).rgb;
		float3 litAlbedo = ColorTintAffectsLighting ? albedo : albedo * lerp( 1.0, i.VertexTint.rgb, DiffuseModulationAmount );
		ramp.z = max( masks2.a, SpecularExponentBlendToFull );
		float exponent = SpecularExponent * ramp.z;
		o.Roughness = pow( 2.0 / ( 2.0 + max( 0.0, exponent ) ), 0.25 );
		o.Metalness = max( masks1.b, MetalnessBlendToFull );
		o.SpecularScale = SpecularScale * max( masks2.r, SpecularBlendToFull ) * ( SpecularWarp ? max( warp.b, o.Metalness ) : warp.b );
		specularTint = lerp( color.rgb, SpecularColor, max( masks2.b, ReflectionsTintByBaseBlendToNone ) );
		float mask = saturate( max( masks1.g, DiffuseWarpBlendToFull ) );
		ramp.xy = MaskSelectsWarpRow ? float2( mask, 1 ) : float2( warp.g, mask );
		o.Albedo = litAlbedo;
		glow = saturate( glow );
		o.DiffuseScale = 1.0 - glow;
		o.Emission = RimLightColor * ( warp.r * max( masks2.g, EnvMapBlendToFull ) * RimLightScale );
		if ( HasCubeMap )
		{
			float3 reflected = reflect( -i.View, o.Normal );
			float3 weight = specularTint * o.SpecularScale;
			if ( MaskCubeMapByMetalness ) weight = o.Metalness;
			if ( MaskCubeMapBySeparateMask ) weight = baseInput.Sample( CubeMapSeparateMask, baseInput.Uv ).g;
			o.Emission += i.Sample( CubeMap, reflected ).rgb * ( CubeMapScalar * IlluminationScale * WorldIlluminationScale ) * weight;
		}
		o.Emission = lerp( o.Emission, TintSelfIllum ? litAlbedo : albedo, glow );
		float alpha = color.a;
		if ( SeparateAlphaTransform )
			alpha = SampleColor( TransformUv( i, AlphaTexCoordScale, AlphaTexCoordRotation, AlphaTexCoordOffset ) ).a;
		if ( HasAlphaAnglePower && AlphaAnglePower > 0 )
			alpha *= pow( saturate( abs( dot( g_vCameraDirWs, o.Normal ) ) ), AlphaAnglePower );
		alpha *= lerp( 1.0, warp.b, FresnelModulatesAlpha );
		o.Opacity = i.VertexTint.a * ( Cutout || Translucent || Additive || EnableCloak ? alpha : 1.0 ) * OpacityScale;
		o.AlphaTestReference = AlphaTestReference;
		o.Coverage = Cutout && alpha < AlphaTestReference ? 0.0 : 1.0;
		dissolveEdge = 0;
		if ( EnableDissolve != 0 && DissolveAmount > 0 )
		{
			float2 uv = baseInput.Uv * DissolveScale;
			float noise = ValueNoise( uv ) * 0.125 + ValueNoise( uv * 0.5 ) * 0.25 + ValueNoise( uv * 0.25 ) * 0.5;
			float distance = noise - DissolveAmount;
			if ( distance < 0 )
			{
				o.Coverage = 0;
				o.Opacity = 0;
			}
			dissolveEdge = 1 - smoothstep( 0, max( DissolveEdgeWidth, 0.000001 ), distance );
		}
		o.Additive = Additive;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float3 tint;
		float3 ramp;
		float dissolveEdge;
		ReadSurface( i, o, tint, ramp, dissolveEdge );
	}

	float3 ApplyMaterialCloak( SurfaceInput i, float3 normal, float3 color )
	{
		float factor = saturate( MaterialCloakFactor );
		float facing = saturate( dot( i.Normal, i.View ) );
		float weight = CloakIntensity * ( 1 - smoothstep( 0.4, 0.425, 1 - factor * ( facing + 1.35 ) ) );
		if ( weight <= 0 ) return color;

		float2 offset = Vector3WsToVs( normal ).xy * ( ( 1 - factor ) * CloakRefractAmount );
		float2 uv = saturate( i.ScreenUv + offset ) * i.FrameBufferUvScale;
		float3 background = CloakBackground.SampleLevel( g_WarpSampler, uv, 0 ).rgb;
		if ( CloakBlurAmount > 0 )
		{
			static const float2 taps[8] = {
				float2( -0.0876, 0.9703 ), float2( 0.4802, 0.5651 ),
				float2( 0.1851, 0.1580 ), float2( -0.2616, -0.0617 ),
				float2( -0.5477, -0.6603 ), float2( -0.5325, 0.0711 ),
				float2( -0.0751, -0.8954 ), float2( 0.6384, 0.4054 )
			};
			for ( int tap = 0; tap < 8; tap++ )
				background += CloakBackground.SampleLevel( g_WarpSampler, uv + taps[tap] * CloakBlurAmount, 0 ).rgb;
			background /= 9;
		}
		float brightness = lerp( 0.8 + 0.4 * ( 1 - facing ), 1, factor * factor );
		float3 tint = lerp( CloakColorTint, 1, saturate( ( factor - 0.75 ) * 4 ) );
		return lerp( color, background * brightness * tint, weight );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		float3 tint;
		float3 ramp;
		float dissolveEdge;
		ReadSurface( i, o, tint, ramp, dissolveEdge );
		o = lighting.ApplyDecals( o );
		float3 specular = lerp( 0.04, o.Albedo, o.Metalness ) * tint * o.SpecularScale;
		SurfaceLight lit = lighting.LightMaterialWithSpecular( o, specular );
		bool warpDiffuse = DiffuseWarp && ramp.y > 0;
		if ( warpDiffuse || SpecularWarp )
		{
			float3 warpedDiffuse = 0;
			float3 warpedSpecular = 0;
			float3 reflected = reflect( -i.View, o.Normal );
			uint count = Light::CountAll( i.ScreenPosition );
			for ( uint k = 0; k < count; k++ )
			{
				Light light = Light::From( i.Position, i.ScreenPosition, k, i.Uv2, i.FaceNormal );
				if ( warpDiffuse && light.LightData.IsDiffuseEnabled() )
				{
					float x = saturate( dot( o.Normal, light.Direction ) * 0.5 + 0.5 );
					if ( !ShadowsAfterWarp ) x *= light.Visibility;
					float3 response = i.SampleLevel( DiffuseWarpMap, float2( x, ramp.x ), 0, g_WarpSampler ).rgb;
					if ( ShadowsAfterWarp ) response *= light.Visibility;
					warpedDiffuse += response * light.Color * light.Attenuation;
				}
				if ( SpecularWarp && light.LightData.IsSpecularEnabled() )
				{
					float x = saturate( dot( reflected, light.Direction ) );
					float3 response = i.SampleLevel( SpecularWarpMap, float2( x, ramp.z ), 0, g_WarpSampler ).rgb;
					warpedSpecular += response * light.Color * ( light.Visibility * light.Attenuation );
				}
			}
			if ( warpDiffuse ) lit.Diffuse = lerp( lit.Diffuse, warpedDiffuse, ramp.y );
			if ( SpecularWarp ) lit.Specular = warpedSpecular * tint * o.SpecularScale;
		}
		lit.IndirectDiffuse *= AmbientScale;
		float lightScale = o.DiffuseScale * IlluminationScale * WorldIlluminationScale;
		lit.DiffuseColor *= lightScale;
		lit.Specular *= lightScale;
		lit.IndirectSpecular *= lightScale;
		float3 color = lit.Color( o ) * OverbrightFactor;
		if ( EnableCloak ) color = ApplyMaterialCloak( i, o.Normal, color );
		if ( ColorTintAffectsLighting ) color *= lerp( 1.0, i.VertexTint.rgb, DiffuseModulationAmount );
		color = lerp( color, DissolveEdgeColor, dissolveEdge );
		color = lerp( color, GlowColor, GlowAmount );
		if ( lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
};

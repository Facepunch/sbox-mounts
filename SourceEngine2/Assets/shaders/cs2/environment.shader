import sbox.surface.v1;
#include "surface_layers.slangh"
#include "environment_occlusion.slangh"
#include "environment_color.slangh"
#include "environment_height_trace.slangh"

float2 MapWetness < Attribute( "CS2MapWetness" ); Default2( 1, 0 ); >;

float3 MapRain < Attribute( "CS2MapRain" ); Default3( 1, 1, 0 ); >;

public struct EnvironmentPaint
{
	public float4 Weights : TEXCOORD4;
	public float4 Tint : COLOR0;
	public float HasTint : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), Subsurface( SubsurfaceModel.Wrap ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" ), ShaderFlagOf( "NoZPrepass", "DisableZPrepass" )]
public struct EnvironmentSurface : ISurface
{
	typealias Varyings = EnvironmentPaint;

	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool Wetness;
	Texture2D RainRipples;
	float WetnessStrength = 1;
	float RippleStrength = 1;
	float RainStrength = 1;
	float WetnessDarkeningStrength1 = 1;
	bool WetnessUseHeightmapAdjustments;
	float HeightMapScale1 = 1;
	float HeightMapZeroPoint1 = 0.5;
	bool PuddlesOnVerticalSurfaces;
	float PuddleStrength = 1;
	float PuddleBlendSoftness = 0.08;
	float PuddleRoughness = 0.02;
	float PuddleSedimentHeight = 0.9;
	float PuddleSedimentOpacity = 0.25;
	float3 PuddleSedimentColor = float3( 0.62, 0.56, 0.5 );
	float WetEdgeSpread = 0.2;
	float WetEdgeStrength = 0.5;

#include "environment_wetness.slangh"

	[Srgb, Opacity] Texture2D Color1;
	Texture2D Height1;
	[Feature] bool ParallaxOcclusion;
	float ParallaxStrength1 = 1;
	Texture2D Normal1;
	[Feature] bool DetailNormal;
	Texture2D NormalDetail1;
	float DetailTextureNormalContrast1 = 1;
	float2 DetailTexCoordScale1 = 1;
	float2 DetailTexCoordCenter1 = 0.5;
	float2 DetailTexCoordOffset1;
	float DetailTexCoordRotation1;
	int DetailUVSet1 = -1;
	int UVSet1 = 1;
	float2 TexCoordScale1 = 1;
	float2 TexCoordCenter1 = 0.5;
	float2 TexCoordOffset1;
	float TexCoordRotation1;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	bool ModelTint1 = true;
	bool Metalness1 = true;
	float TintMaskBrightness1 = 1;
	float TintMaskContrast1 = 1;
	[Feature] bool MaterialReference;
	float TextureNormalContrast1 = 1;
	float TextureRoughnessBrightness1 = 1;
	float TextureRoughnessContrast1 = 1;
	float3 TextureColorTint1 = 1;
	float TextureColorBrightness1 = 1;
	float TextureColorContrast1 = 1;
	float3 AverageColor1;
	float TextureColorSaturation1 = 1;
	int ColorCorrectionMode1;
	float3 AmbientOcclusionLevels1 = float3( 0, 0.5, 1 );
	[Feature] bool DoNotCastShadows;
	[Feature] bool DisableZPrepass;
	[Feature, AlphaTest] bool AlphaTest;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;

	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		paint.Tint.rgb = ColorTint * lerp( 1.0, paint.Tint.rgb, paint.HasTint * paint.Tint.a );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled;
		float2 baseUv = UVSet1 == 2 ? i.Uv2 : i.Uv;
		float2 uv = RotateTextureUv( baseUv * TexCoordScale1 - TexCoordCenter1, TexCoordRotation1 )
			+ TexCoordCenter1 + TexCoordOffset1;
		float4 gradient = LayerGradient( i, UVSet1, TexCoordScale1, TexCoordRotation1 );
		float2 displacement = 0;
		if ( ParallaxOcclusion && UVSet1 != 0 && ParallaxStrength1 != 0 )
		{
			float3 dx = ddx( i.PositionFromOrigin ), dy = ddy( i.PositionFromOrigin );
			float2 ray = ParallaxRay( dx, dy, i.Normal, i.View );
			float mip = max( 2.0, Height1.Get().CalculateLevelOfDetail( g_MaterialFiltering, uv ) );
			float height = TraceLayerHeight( Height1, uv, gradient, ray, length( cross( dx, dy ) ), mip,
				MaterialReference ? HeightMapZeroPoint1 : 0.5, ParallaxStrength1 * ( MaterialReference ? HeightMapScale1 : 1 ) );
			displacement = ray * height;
			uv += gradient.xy * displacement.x + gradient.zw * displacement.y;
		}
		float4 color = i.SampleGrad( Color1, uv, gradient.xy, gradient.zw );
		float3 normal = i.SampleGrad( Normal1, uv, gradient.xy, gradient.zw ).rgb;

		float4 masks = i.SampleGrad( Height1, uv, gradient.xy, gradient.zw );
		float tintMask = MaterialReference ? saturate( ( ( masks.g - 0.5 ) * TintMaskContrast1 + 0.5 ) * TintMaskBrightness1 ) : saturate( masks.g );
		color = EnvironmentColor( color, TextureColorTint1, tintMask, AverageColor1, TextureColorContrast1, TextureColorBrightness1, TextureColorSaturation1, ColorCorrectionMode1 );
		o.Albedo = ApplyModelTint( color.rgb, SrgbGammaToLinear( i.VertexTint.rgb ), tintMask, !MaterialReference || ModelTint1 ? ModelTintAmount : 0 )
			* lerp( 1.0, i.Varyings.Tint.rgb, tintMask );
		o.Normal = EnvironmentNormal( i, normal.rg, TexCoordRotation1 );
		if ( MaterialReference && TextureNormalContrast1 != 1 )
			o.Normal = normalize( lerp( i.Normal, o.Normal, TextureNormalContrast1 ) );
		if ( DetailNormal && DetailTextureNormalContrast1 != 0 )
		{
			int uvSet = DetailUVSet1 == -1 ? UVSet1 : DetailUVSet1;
			float2 detailUv = uvSet == 2 ? i.Uv2 : i.Uv;
			detailUv = RotateTextureUv( detailUv * DetailTexCoordScale1 - DetailTexCoordCenter1, DetailTexCoordRotation1 )
				+ DetailTexCoordCenter1 + DetailTexCoordOffset1;
			float4 detailGradient = LayerGradient( i, uvSet, DetailTexCoordScale1, DetailTexCoordRotation1 );
			float2 packed = i.SampleGrad( NormalDetail1, detailUv, detailGradient.xy, detailGradient.zw ).rg;
			float3 detail = EnvironmentNormal( i, packed, DetailTexCoordRotation1 );
			float3 perturbation = normalize( lerp( i.Normal, detail, DetailTextureNormalContrast1 ) ) - i.Normal;
			o.Normal = normalize( o.Normal + perturbation );
		}
		o.Roughness = saturate( ( ( normal.b - 0.5 ) * TextureRoughnessContrast1 + 0.5 ) * TextureRoughnessBrightness1 );
		o.Metalness = !MaterialReference || Metalness1 ? masks.a : 0;
		float occlusion = AlphaTest ? masks.b : color.a;
		o.AmbientOcclusion = EnvironmentOcclusion( occlusion, AmbientOcclusionLevels1 );
		float2 wetPaint = i.Varyings.Weights.zw;
		if ( Wetness && wetPaint.x > 0 && WetnessStrength + PuddleStrength > 0 )
		{
			float height = WetnessUseHeightmapAdjustments ? max( 0, ( masks.r + 0.5 - HeightMapZeroPoint1 ) * HeightMapScale1 ) : masks.r;
			ApplyWetness( i, o, wetPaint, height, WetnessDarkeningStrength1 );
		}
		o.Opacity = AlphaTest ? color.a : 1;
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
	}
}

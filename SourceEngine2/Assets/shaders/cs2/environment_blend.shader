import sbox.surface.v1;
#include "surface_layers.slangh"
#include "environment_occlusion.slangh"
#include "environment_color.slangh"

float2 MapWetness < Attribute( "CS2MapWetness" ); Default2( 1, 0 ); >;

float3 MapRain < Attribute( "CS2MapRain" ); Default3( 1, 1, 0 ); >;

static float snowCoverage;
static float snowGlintWeight;
static float4 snowGlintCell;
#include "environment_snow.slangh"

public struct BlendPaint
{
	public float4 Weights : TEXCOORD4;
	public float4 Tint : COLOR0;
	public float HasTint : HAS_COLOR0;
	public float3 ProjectionOffset;
}

static const float3 ProjectionScale = float3( -1, 1, -1 ) / 64;

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), Subsurface( SubsurfaceModel.Wrap ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct EnvironmentBlend : ISurface
{
	typealias Varyings = BlendPaint;

	[Feature] bool ParallaxOcclusion;
	bool SnowLayer1;
	bool SnowLayer2;
	bool SnowLayer3;
	float SnowGlintStrength1 = 1;
	float SnowGlintStrength2 = 1;
	float SnowGlintStrength3 = 1;
	float SnowGlintSparkle = 1;
	float SnowGlintTwinkleSpeed = 5;
	float SnowGlintTwinkleAmount = 0.02;
	float ParallaxStrength1 = 1;
	float ParallaxStrength2 = 1;
	float ParallaxStrength3 = 1;

	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool Wetness;
	Texture2D RainRipples;
	float WetnessStrength = 1;
	float RippleStrength = 1;
	float RainStrength = 1;
	bool WetnessUseHeightmapAdjustments;
	float WetnessDarkeningStrength1 = 1;
	float WetnessDarkeningStrength2 = 1;
	float WetnessDarkeningStrength3 = 1;
	bool PuddlesOnVerticalSurfaces;
	float PuddleStrength = 1;
	float PuddleBlendSoftness = 0.08;
	float PuddleRoughness = 0.02;
	float PuddleSedimentHeight = 0.9;
	float PuddleSedimentOpacity = 0.25;
	float3 PuddleSedimentColor = float3( 0.62, 0.56, 0.5 );
	float WetEdgeSpread = 0.2;
	float WetEdgeStrength = 0.5;

	float WetHeight( float height, float zeroPoint, float scale )
	{
		if ( NewBlending ) return ( height - zeroPoint ) * scale * WetnessUnderlyingHeightMapInfluence + 0.5;
		return WetnessUseHeightmapAdjustments ? max( 0, ( height + 0.5 - zeroPoint ) * scale ) : height;
	}

#include "environment_wetness.slangh"
	float PuddleHeight = 0.5;
	float WetEdgeSoftness = 0.2;
	float HorizontalSurfaceTolerance = 32;

	void ApplyNewBlendWetness( SurfaceInput<Varyings> i, inout SurfaceOutput o, float2 paint, float height, float darkening )
	{
		float wetPaint = saturate( min( min( paint.x, MapWetness.x ), 1 - 2 * saturate( MapWetness.y - 0.5 ) ) );
		float excess = saturate( wetPaint - 0.75 );
		float coverage = wetPaint + 4 * excess * excess;
		float fade = saturate( coverage * 20 );
		if ( fade == 0 ) return;

		float top = pow( saturate( i.Normal.z ), HorizontalSurfaceTolerance );
		float depth = wetPaint - height - 0.65 + PuddleHeight;
		float puddle = saturate( depth / max( PuddleBlendSoftness, 0.000001 ) + 0.5 ) * top * fade;
		float edge = saturate( ( depth + WetEdgeSpread ) / max( WetEdgeSoftness, 0.000001 ) + 0.5 ) * WetEdgeStrength * fade;
		float noise = i.Sample( RainRipples, i.Position.xy * 0.006 ).a;
		float wet = saturate( 2 * coverage - 0.5 * lerp( 0.5, noise, saturate( top * 20 ) ) - 0.5 * height + 0.25 );
		wet = max( wet * WetnessStrength * fade * ( 1 - saturate( 2 * MapWetness.y ) ), max( puddle, edge ) );

		float3 waterNormal = float3( 0, 0, 1 );
		float rippleRoughness = 0;
		float splash = 0;
		if ( wet > 0.5 )
		{
			float ripples = RippleStrength * MapRain.y;
			if ( ripples > 0 && puddle > 0 )
			{
				waterNormal.xy += PuddleRipples( i, paint.x, rippleRoughness ) * ( top * ripples );
				rippleRoughness *= ripples;
			}
			float rain = RainStrength * MapRain.x * MapRain.x;
			if ( rain > 0 && top > 0 )
			{
				float3 impact = RainImpacts( i.Position.xy, i.Time, rain, puddle, height ) * top;
				waterNormal.xy += impact.xy;
				splash = impact.z;
			}
		}

		float sediment = puddle * saturate( depth * puddle * PuddleSedimentOpacity * 12 );
		float3 absorption = saturate( pow( o.Albedo, 0.25 ) * ( wet * o.Roughness * 8 ) ) * darkening;
		float3 albedo = lerp( o.Albedo, pow( o.Albedo, 1.3 ) * 0.8, absorption ) * lerp( 1, o.AmbientOcclusion, puddle );
		o.Albedo = lerp( albedo, SrgbGammaToLinear( PuddleSedimentColor ), sediment ) * ( 1 + splash ) + 0.1 * splash;
		ApplyPuddleNormals( o, normalize( waterNormal ), sediment, puddle );
		float roughnessWeight = max( puddle, ( 1 - o.Roughness * o.Roughness ) * wet );
		o.Roughness = saturate( lerp( o.Roughness, PuddleRoughness, roughnessWeight ) + rippleRoughness + 0.5 * length( fwidth( o.Normal ) ) );
		o.AmbientOcclusion = lerp( o.AmbientOcclusion, 1, puddle );
	}


	[Srgb] Texture2D Color1;
	[Srgb] Texture2D Color2;
	[Srgb] Texture2D Color3;
	[Feature, ParameterKey( "SharedColorOverlay" )] bool UseSharedOverlay;
	[Srgb] Texture2D SharedColorOverlay;
	int ColorOverlayUVSet = 2;
	int ColorOverlayMode;
	int ColorOverlayTintMask;
	float3 ColorOverlayLayerStrengths = 1;
	float3 ColorOverlayTintMaskStrengths;
	float2 OverlayTexCoordScale = 1;
	float2 OverlayTexCoordCenter = 0.5;
	float2 OverlayTexCoordOffset;
	float OverlayTexCoordRotation;
	float OverlayBrightnessContrast = 1;
	float OverlayDarknessContrast = 1;
	float ColorOverlay2;
	float ColorReplace2 = 1;
	float ColorOverlay3;
	float ColorReplace3 = 1;
	float NormalCombine2;
	float NormalReplace2 = 1;
	float NormalCombine3;
	float NormalReplace3 = 1;
	float AOCombine2;
	float AOReplace2 = 1;
	float RoughnessCombine2;
	float RoughnessReplace2 = 1;
	float MetalnessCombine2;
	float MetalnessReplace2 = 1;
	float AOCombine3;
	float AOReplace3 = 1;
	float RoughnessCombine3;
	float RoughnessReplace3 = 1;
	float MetalnessCombine3;
	float MetalnessReplace3 = 1;
	Texture2D Normal1;
	Texture2D Normal2;
	Texture2D Normal3;
	[Feature] bool DetailNormal;
	Texture2D NormalDetail1;
	Texture2D NormalDetail2;
	Texture2D NormalDetail3;
	int DetailUVSet1 = -1;
	int DetailUVSet2 = -1;
	int DetailUVSet3 = -1;
	float2 DetailTexCoordScale1 = 1;
	float2 DetailTexCoordScale2 = 1;
	float2 DetailTexCoordScale3 = 1;
	float2 DetailTexCoordCenter1 = 0.5;
	float2 DetailTexCoordCenter2 = 0.5;
	float2 DetailTexCoordCenter3 = 0.5;
	float2 DetailTexCoordOffset1;
	float2 DetailTexCoordOffset2;
	float2 DetailTexCoordOffset3;
	float DetailTexCoordRotation1;
	float DetailTexCoordRotation2;
	float DetailTexCoordRotation3;
	float DetailTextureNormalContrast1 = 1;
	float DetailTextureNormalContrast2 = 1;
	float DetailTextureNormalContrast3 = 1;
	Texture2D Height1;
	Texture2D Height2;
	Texture2D Height3;
	int UVSet1 = 1;
	int UVSet2 = 1;
	int UVSet3 = 1;
	float2 TexCoordScale1 = 1;
	float2 TexCoordScale2 = 1;
	float2 TexCoordScale3 = 1;
	float2 TexCoordCenter1 = 0.5;
	float2 TexCoordCenter2 = 0.5;
	float2 TexCoordCenter3 = 0.5;
	float2 TexCoordOffset1;
	float2 TexCoordOffset2;
	float2 TexCoordOffset3;
	float TexCoordRotation1;
	float TexCoordRotation2;
	float TexCoordRotation3;
	float HeightMapScale1 = 1;
	float HeightMapScale2 = 1;
	float HeightMapScale3 = 1;
	float HeightMapZeroPoint1 = 0.5;
	float HeightMapZeroPoint2 = 0.5;
	float HeightMapZeroPoint3 = 0.5;
	float BlendSoftness2 = 0.01;
	float BlendSoftness3 = 0.01;
	float BlendSoftnessDistanceModifierStrength = 1;
	float UnderlyingHeightMapInfluence2 = 1;
	float UnderlyingHeightMapInfluence3 = 1;
	float WetnessUnderlyingHeightMapInfluence = 1;
	float MaskWithHeight2;
	float MaskWithHeight3;
	bool Metalness1 = true;
	bool Metalness2 = true;
	bool Metalness3 = true;
	float TextureNormalContrast1 = 1;
	float TextureNormalContrast2 = 1;
	float TextureNormalContrast3 = 1;
	float TextureRoughnessContrast1 = 1;
	float TextureRoughnessContrast2 = 1;
	float TextureRoughnessContrast3 = 1;
	float TextureRoughnessBrightness1 = 1;
	float TextureRoughnessBrightness2 = 1;
	float TextureRoughnessBrightness3 = 1;
	float3 AmbientOcclusionLevels1 = float3( 0, 0.5, 1 );
	float3 AmbientOcclusionLevels2 = float3( 0, 0.5, 1 );
	float3 AmbientOcclusionLevels3 = float3( 0, 0.5, 1 );
	float3 TextureColorTint1 = 1;
	float TextureColorBrightness1 = 1;
	float TextureColorContrast1 = 1;
	float3 AverageColor1;
	float TextureColorSaturation1 = 1;
	int ColorCorrectionMode1;
	float3 TextureColorTint2 = 1;
	float TextureColorBrightness2 = 1;
	float TextureColorContrast2 = 1;
	float3 AverageColor2;
	float TextureColorSaturation2 = 1;
	int ColorCorrectionMode2;
	float3 TextureColorTint3 = 1;
	float TextureColorBrightness3 = 1;
	float TextureColorContrast3 = 1;
	float3 AverageColor3;
	float TextureColorSaturation3 = 1;
	int ColorCorrectionMode3;
	float TintMaskContrast1 = 1;
	float TintMaskContrast2 = 1;
	float TintMaskContrast3 = 1;
	float TintMaskBrightness1 = 1;
	float TintMaskBrightness2 = 1;
	float TintMaskBrightness3 = 1;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	bool ModelTint1 = true;
	bool ModelTint2 = true;
	int VertexColorMode1;
	int VertexColorMode2;
	int VertexColorMode3;
	bool ModelTint3 = true;
	[Feature, ParameterKey( "EnableLayer_3" )] bool ThirdLayer;
	[Feature, ParameterKey( "UseNewBlending" )] bool NewBlending;
	[Feature, ParameterKey( "BlendByFacingDirection_2" )] bool DirectionalLayer2;
	[Feature, ParameterKey( "BlendByFacingDirection_3" )] bool DirectionalLayer3;
	[Feature, ParameterKey( "BlendEffects_2" )] bool Layer2Border;
	[Feature, ParameterKey( "BorderBlendMode_2" ), Range( 0, 3 )] int BorderMode2;
	[Feature, ParameterKey( "BorderRoughness_2" )] bool UseBorderRoughness2;
	float BevelSpread2 = 0.1;
	float BevelSoftness2 = 0.1;
	float BevelStrength2;
	float BevelCurve2;
	float BevelOffset2;
	float2 BevelLayerAmount2 = 1;
	float BorderSpread2 = 0.1;
	float BorderSoftness2 = 0.1;
	float BorderOffset2;
	float2 BorderLayerAmount2 = float2( 1, 0 );
	float3 BorderTint2 = 1;
	bool BorderTintMask2;
	float BorderRoughness2 = 0.5;
	[Feature, ParameterKey( "BlendEffects_3" )] bool Layer3Border;
	[Feature, ParameterKey( "BorderBlendMode_3" ), Range( 0, 3 )] int BorderMode3;
	[Feature, ParameterKey( "BorderRoughness_3" )] bool UseBorderRoughness3;
	float BevelSpread3 = 0.1;
	float BevelSoftness3 = 0.1;
	float BevelStrength3;
	float BevelCurve3;
	float BevelOffset3;
	float2 BevelLayerAmount3 = 1;
	float BorderSpread3 = 0.1;
	float BorderSoftness3 = 0.1;
	float BorderOffset3;
	float2 BorderLayerAmount3 = float2( 1, 0 );
	float3 BorderTint3 = 1;
	bool BorderTintMask3;
	float BorderRoughness3 = 0.5;
	float3 FacingDirection2 = float3( 0, 0, 1 );
	float3 FacingDirection3 = float3( 0, 0, 1 );
	float FacingDirectionMaskSpread2 = 0.5;
	float FacingDirectionMaskSpread3 = 0.5;
	float FacingDirectionMaskSoftness2 = 0.1;
	float FacingDirectionMaskSoftness3 = 0.1;
	float FacingDirectionMaskNormalMapStrength2 = 1;
	float FacingDirectionMaskNormalMapStrength3 = 1;
	[Feature, AlphaTest] bool AlphaTest;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;

	static float2 LayerUv( float2 uv, float2 scale, float2 center, float2 offset, float rotation )
	{
		return RotateTextureUv( uv * scale - center, rotation ) + center + offset;
	}

	float OverlayStrength( int layer, float mask )
	{
		if ( NewBlending )
		{
			float strength = ColorOverlayTintMaskStrengths[layer - 1];
			return ColorOverlayLayerStrengths[layer - 1] * lerp( 1.0, strength > 0 ? mask : 1 - mask, abs( strength ) );
		}
		if ( ColorOverlayMode != 0 && ColorOverlayMode != layer ) return 0;
		return ColorOverlayTintMask == 0 || ColorOverlayTintMask == layer ? mask : 1;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		// The camera-relative position has the same gradients as the absolute position used for sampling.
		paint.Tint.rgb = lerp( 1.0, paint.Tint.rgb, paint.HasTint * paint.Tint.a );
		paint.ProjectionOffset = v.Position * ProjectionScale;
	}

	struct Projection
	{
		int first;
		int second;
		float blend;
	}

	static Projection Project( float3 normal )
	{
		float3 n = abs( normal );
		Projection p;
		p.first = n.x > n.y && n.x > n.z ? 0 : n.y > n.z ? 1 : 2;
		int a = (p.first + 1) % 3, b = (p.first + 2) % 3;
		p.second = n[a] > n[b] ? a : b;
		float2 w = saturate( (float2( n[p.first], n[p.second] ) - 0.5773) * 2.365744 );
		p.blend = w.y / max( w.x + w.y, 0.000001 );
		return p;
	}

	static float2 PlaneUv( float3 p, int axis )
	{
		return axis == 0 ? p.yz : axis == 1 ? p.xz : p.xy;
	}

	float4 SamplePlane( SurfaceInput<Varyings> i, MaterialTexture2D texture, int axis, float2 scale )
	{
		return i.SampleGrad( texture, PlaneUv( i.Position * ProjectionScale, axis ) * scale,
			PlaneUv( i.VaryingsDdx.ProjectionOffset, axis ) * scale, PlaneUv( i.VaryingsDdy.ProjectionOffset, axis ) * scale );
	}

	float4 SampleLayer( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 uv, int uvSet, float2 scale, Projection p, float4 gradient )
	{
		if ( uvSet != 0 ) return i.SampleGrad( texture, uv, gradient.xy, gradient.zw );
		float4 first = SamplePlane( i, texture, p.first, scale );
		if ( p.blend == 0 ) return first;
		return lerp( first, SamplePlane( i, texture, p.second, scale ), p.blend );
	}

	// Height filtering follows the parallax-shifted UV. Color and normal maps retain the original footprint.
	float4 SampleHeight( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 uv, int uvSet, float2 scale, Projection p, float4 gradient )
	{
		if ( ParallaxOcclusion && uvSet != 0 && !kSampleWithGradients && !i.Gradients )
			return i.Sample( texture, uv );
		return SampleLayer( i, texture, uv, uvSet, scale, p, gradient );
	}

	static float3 PlaneNormal( float2 packed, int axis )
	{
		float2 xy = float2( packed.x + packed.y - 1.00392163, packed.x - packed.y );
		float3 n = normalize( float3( xy, 1 - abs( xy.x ) - abs( xy.y ) ) );
		return axis == 0 ? float3( 0, n.x, n.y ) : axis == 1 ? float3( -n.x, 0, n.y ) : float3( -n.x, -n.y, 0 );
	}

	struct LayerSurface
	{
		float3 normal;
		float roughness;
	};

	LayerSurface SampleLayerSurface( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 uv, int uvSet, float2 scale,
		Projection p, float4 gradient, float rotation, float normalContrast, float roughnessContrast, float roughnessBrightness )
	{
		LayerSurface surface;
		if ( uvSet != 0 )
		{
			float3 sample = i.SampleGrad( texture, uv, gradient.xy, gradient.zw ).rgb;
			surface.normal = EnvironmentNormal( i, sample.rg, rotation );
			surface.roughness = sample.b;
		}
		else
		{
			float3 sample = SamplePlane( i, texture, p.first, scale ).rgb;
			float3 perturbation = PlaneNormal( sample.rg, p.first );
			surface.roughness = sample.b;
			if ( p.blend > 0 )
			{
				sample = SamplePlane( i, texture, p.second, scale ).rgb;
				perturbation = lerp( perturbation, PlaneNormal( sample.rg, p.second ), p.blend );
				surface.roughness = lerp( surface.roughness, sample.b, p.blend );
			}
			surface.normal = normalize( i.Normal + perturbation );
		}
		if ( normalContrast != 1 )
			surface.normal = normalize( lerp( i.Normal, surface.normal, normalContrast ) );
		surface.roughness = saturate( ( ( surface.roughness - 0.5 ) * roughnessContrast + 0.5 ) * roughnessBrightness );
		return surface;
	}

	float3 ApplyDetailNormal( SurfaceInput<Varyings> i, float3 normal, MaterialTexture2D texture, Projection projection,
		int layerSet, float2 layerScale, int detailSet, float2 scale, float2 center, float2 offset, float rotation, float strength )
	{
		if ( strength == 0 ) return normal;
		int uvSet = detailSet == -1 ? layerSet : detailSet;
		float2 inheritedScale = detailSet == -1 ? layerScale : float2( 1 );
		float2 uv = LayerUv( uvSet == 2 ? i.Uv2 : i.Uv, scale, center, offset, rotation ) * inheritedScale;
		LayerSurface detail = SampleLayerSurface( i, texture, uv, uvSet, scale * inheritedScale, projection, LayerGradient( i, uvSet, scale, rotation ) * inheritedScale.xyxy, rotation, strength, 1, 1 );
		return normalize( normal + detail.normal - i.Normal );
	}

	static float3 BlendLayerNormal( float3 geometric, float3 base, float3 layer, float weight, float combine, float replace )
	{
		if ( weight <= 0.05 ) return base;
		if ( combine != 0 )
			base = lerp( base, normalize( base + layer - geometric ), weight * combine );
		return lerp( base, layer, weight * replace );
	}

	static float FacingMask( float3 direction, float3 normal, float spread, float softness )
	{
		if ( direction.z == 0 ) direction.z = 0.0001;
		float facing = dot( normalize( direction ), normal ) - 1 + 2 * spread;
		return saturate( 0.5 + facing / max( 2 * softness, 0.00001 ) );
	}

	static float4 BlendLayerColor( float4 base, float4 layer, float weight, float overlay, float replace )
	{
		float3 rgb = base.rgb;
		if ( weight > 0.05 )
		{
			if ( overlay != 0 )
				rgb *= lerp( 1.0, 2 * SrgbLinearToGamma( layer.rgb ), weight * overlay );
			rgb = lerp( rgb, layer.rgb, weight * replace );
		}
		return float4( rgb, lerp( base.a, layer.a, weight ) );
	}

	// Packed as ambient occlusion, roughness, metalness.
	static float3 BlendSurfaceChannels( float3 base, float3 layer, float weight, float3 combine, float3 replace )
	{
		if ( weight <= 0.05 ) return base;
		float3 multiplier = float3( layer.x, 1 + 2 * ( layer.y - base.y ), 2 * layer.z );
		return lerp( base * lerp( 1.0, multiplier, weight * combine ), layer, weight * replace );
	}

	// Masked, unmasked and disabled layers contribute separately to the mask and enable weights.
	static float2 VertexColorLayer( int mode, float mask )
	{
		return float2( mask + (mode != 0 ? 1.0 : 0.0), mode != 2 ? 1.0 : 0.0 );
	}

	float MipSoftness( MaterialTexture2D texture, float2 uv, float scaledHeight )
	{
		float mip = texture.Get().CalculateLevelOfDetail( g_MaterialFiltering, uv );
		return mip * mip * ( 0.0125 + fwidth( scaledHeight ) ) * 0.02 * BlendSoftnessDistanceModifierStrength;
	}

	float Weight( float paint, float2 softnesses, float2 heights, float2 scale, float2 zero, float maskWithHeight, out float2 levels )
	{
		float softness = softnesses.y;
		float2 span = scale + softnesses;
		float bottom = -zero.x * span.x - ( 1 - zero.y ) * span.y - softness;
		float top = ( 1 - zero.x ) * span.x + zero.y * span.y;
		levels = heights * float2( span.x, scale.y == softness ? 0.0001 : scale.y - softness );
		levels.y += lerp( bottom, top, paint );
		float2 weights = max( levels - max( levels.x, levels.y ) + softness, 0 );
		float coverage = weights.y / ( weights.x + weights.y + 0.0001 );
		return saturate( coverage * lerp( 1.0, 2.0 * ( heights.y + zero.y ), maskWithHeight ) );
	}

	static float ThreeLayerWeight( float2 lowerLevels, float lowerHeight, float upperLevel, float softness, float heightMask )
	{
		float3 weights = max( float3( lowerLevels, upperLevel ) - max( lowerHeight, upperLevel ) + softness, 0 );
		return saturate( weights.z * heightMask / ( weights.x + weights.y + weights.z + 0.0001 ) );
	}

	static float HeightBlendWeight( float difference, float paint, float softness, float heightMask )
	{
		float width = 0.02 + softness * 0.25;
		float weight = saturate( 0.5 + difference / ( 2 * softness ) );
		float high = saturate( paint + difference * 0.1 + 0.2 );
		float low = saturate( paint + difference * 0.05 - 0.05 );
		weight = lerp( weight, 1.0, saturate( ( high - ( 1 - width ) ) / width ) );
		return saturate( weight * saturate( low / width ) * heightMask );
	}

	static float HeightBlendBorder( float difference, float paint, float scale, float spread, float offset, float softness )
	{
		if ( spread <= 0 ) return 0;
		float fade = saturate( paint * 5 ) * saturate( ( 1 - paint ) * 5 );
		float width = spread * ( 0.5 + 0.5 * scale ) * fade;
		float edge = 1 - smoothstep( width - softness, width + softness, abs( difference + offset ) );
		return edge * saturate( 1 - softness / spread * 0.01 ) * saturate( fade * lerp( 4, 1, saturate( softness * 0.5 ) ) );
	}

	struct LayerBevel
	{
		float Spread;
		float Softness;
		float Curve;
		float Offset;
		float Strength;
		float2 LayerAmount;
	}

	// The authored strength already includes the net scale of the material expression (0.01) and shader (100).
	float3 BevelNormal( LayerBevel bevel, float3 position, float3 geometry, float3 normal, float2 levels, float2 heights,
		float difference, float paint, float weight, float scale, float softness )
	{
		if ( bevel.Strength == 0 || !any( bevel.LayerAmount != 0 ) ) return normal;
		float displacement, amount;
		if ( NewBlending )
		{
			float fade = saturate( paint * 5 ) * saturate( ( 1 - paint ) * 5 );
			if ( fade == 0 || bevel.Spread == 0 ) return normal;
			float width = bevel.Spread * ( 0.5 + 0.5 * scale ) * fade;
			float feather = ( softness + bevel.Softness ) * fade;
			float edge = difference + bevel.Offset;
			float t = saturate( 0.5 + 0.5 * edge / ( width + feather ) );
			float exponent = 1 + 10 * bevel.Curve * bevel.Curve;
			displacement = bevel.Curve > 0 ? pow( t, exponent ) : 1 - pow( 1 - t, exponent );
			amount = ( 1 - smoothstep( width - feather, width + feather, abs( edge ) ) )
				* saturate( 1 - 0.01 * feather / bevel.Spread ) * lerp( bevel.LayerAmount.x, bevel.LayerAmount.y, weight ) * bevel.Strength;
		}
		else
		{
			levels += float2( heights.x, -heights.y ) * bevel.Softness + float2( 0, bevel.Spread );
			float2 coverage = max( levels - max( levels.x, levels.y ) + softness + bevel.Softness, 0 );
			float t = coverage.y / ( coverage.x + coverage.y + 0.001 );
			float exponent = max( 0.2, bevel.Curve * 2 );
			float rise = pow( smoothstep( 0, 0.5, t ), exponent );
			float fall = pow( 1 - smoothstep( 0.5, 1, t ), exponent );
			displacement = ( rise + 1 - fall ) * bevel.Strength;
			float fade = saturate( paint * 10 ) * saturate( ( 1 - paint ) * 10 );
			amount = rise * fall * smoothstep( 0, max( bevel.Softness, 0.000001 ), paint ) * fade
				* lerp( 1.0, bevel.LayerAmount.x, weight ) * lerp( bevel.LayerAmount.y, 1.0, weight );
		}
		float3 surface = position + geometry * displacement;
		float3 face = cross( ddy( surface ), ddx( surface ) );
		if ( dot( face, face ) == 0 ) return normal;
		float3 bevel = normalize( lerp( geometry, normalize( face ), amount ) );
		return normalize( normal + bevel - geometry );
	}

	static float BorderCoverage( float2 levels, float paint, float spread, float offset, float softness )
	{
		float fade = saturate( paint * 10 ) * saturate( ( 1 - paint ) * 10 );
		float2 outer = levels + float2( 0, ( spread + offset ) * fade );
		float2 inner = levels + float2( ( spread - offset ) * fade, 0 );
		outer = max( outer - max( outer.x, outer.y ) + softness, 0 );
		inner = max( inner - max( inner.x, inner.y ) + softness, 0 );
		return ( outer.y / ( outer.x + outer.y + 0.001 ) ) * ( ( inner.x + 0.001 ) / ( inner.x + inner.y + 0.001 ) );
	}

	static float3 TintBorderColor( float3 color, float3 tint, int mode )
	{
		if ( mode == 1 ) return tint;
		if ( mode == 2 ) return color * tint * 2;
		if ( mode == 3 )
		{
			float3 chroma = normalize( max( tint, 0.001 ) );
			float3 luma = float3( 0.2125, 0.7154, 0.0721 );
			float luminance = dot( color, luma );
			return saturate( chroma * min( luminance / dot( chroma, luma ), 3 * luminance * max( tint.x, max( tint.y, tint.z ) ) ) );
		}
		return color * tint;
	}

	static void ApplyBorder( inout float4 baseColor, inout float4 layerColor, inout float baseRoughness, inout float layerRoughness,
		float2 amount, float3 tintSrgb, int mode, bool useRoughness, float roughness )
	{
		float3 tint = SrgbGammaToLinear( tintSrgb );
		baseColor.rgb = lerp( baseColor.rgb, TintBorderColor( baseColor.rgb, tint, mode ), amount.x );
		layerColor.rgb = lerp( layerColor.rgb, TintBorderColor( layerColor.rgb, tint, mode ), amount.y );
		if ( useRoughness )
		{
			baseRoughness = lerp( baseRoughness, roughness, amount.x );
			layerRoughness = lerp( layerRoughness, roughness, amount.y );
		}
	}

	static float TintMask( float mask, float contrast, float brightness )
	{
		return saturate( ( ( mask - 0.5 ) * contrast + 0.5 ) * brightness );
	}

#include "environment_parallax.slangh"

	bool FogEnabled = true;

	// The snow lobe replaces a fraction of the sun's Lambert response. The engine supplies its shadow and attenuation.
	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( !light.Sun || snowCoverage <= 0 ) return 0;
		float cosine = dot( o.Normal, light.Direction );
		if ( cosine <= -0.25 ) return 0;
		float diffuse = saturate( cosine );
		float wrap = 0.8 * saturate( (cosine + 0.25) * 0.8 );
		float3 scattered = min( wrap, diffuse ) + float3( 0.6, 1, 4 ) * max( wrap - diffuse, 0 );
		float phase = 0.64 * pow( 1.36 + 1.2 * dot( i.View, light.Direction ), -1.5 );
		float response = 1.3268 + diffuse * (2.138 + diffuse * (1.6777 - 0.3617 * diffuse));
		float3 delta = scattered * lerp( 1.0, phase * response, 0.3 ) - diffuse;
		float3 responseColor = delta * o.Albedo * (1 - o.Metalness) * snowCoverage;
		if ( diffuse > 0 && snowGlintWeight > 0 && snowGlintCell.w < 1 && SnowGlintSparkle > 0 )
		{
			float sparkle = SnowSunGlint( snowGlintCell, o.Normal, i.View, light.Direction, i.Time, SnowGlintTwinkleSpeed, SnowGlintTwinkleAmount );
			responseColor += light.Color * (sparkle * diffuse * SnowGlintSparkle * snowGlintWeight);
		}
		return responseColor * light.Color * (light.Visibility * light.Attenuation);
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled;
		Projection projection = {};
		if ( UVSet1 == 0 || UVSet2 == 0 || (ThirdLayer && UVSet3 == 0) || (UseSharedOverlay && ColorOverlayUVSet == 0)
			|| (DetailNormal && (DetailUVSet1 == 0 || DetailUVSet2 == 0 || (ThirdLayer && DetailUVSet3 == 0))) )
			projection = Project( i.Normal );
		float2 uv1 = LayerUv( UVSet1 == 2 ? i.Uv2 : i.Uv, TexCoordScale1, TexCoordCenter1, TexCoordOffset1, TexCoordRotation1 );
		float2 uv2 = LayerUv( UVSet2 == 2 ? i.Uv2 : i.Uv, TexCoordScale2, TexCoordCenter2, TexCoordOffset2, TexCoordRotation2 );
		float4 paint = i.Varyings.Weights;
		float2 paintedLayers = saturate( paint.xy * 1.1 - 0.05 );
		float2 uv3 = LayerUv( UVSet3 == 2 ? i.Uv2 : i.Uv, TexCoordScale3, TexCoordCenter3, TexCoordOffset3, TexCoordRotation3 );
		float4 g1 = LayerGradient( i, UVSet1, TexCoordScale1, TexCoordRotation1 );
		float4 g2 = LayerGradient( i, UVSet2, TexCoordScale2, TexCoordRotation2 );
		float4 g3 = LayerGradient( i, UVSet3, TexCoordScale3, TexCoordRotation3 );
		float3 worldSlope = 0, layerHeights = 0;
		if ( ParallaxOcclusion ) ApplyParallax( i, paintedLayers, uv1, uv2, uv3, g1, g2, g3, worldSlope, layerHeights );
		float4 h1 = SampleHeight( i, Height1, uv1, UVSet1, TexCoordScale1, projection, g1 );
		float4 h2 = SampleHeight( i, Height2, uv2, UVSet2, TexCoordScale2, projection, g2 );
		float3 layerWeights = normalize( float3( saturate( 1 - paintedLayers.x - paintedLayers.y ), paintedLayers ) );
		float baseAdjustment = layerWeights.x * MipSoftness( Height1, uv1, h1.r * HeightMapScale1 );
		float adjustment2 = baseAdjustment + layerWeights.y * MipSoftness( Height2, uv2, h2.r * HeightMapScale2 );
		float baseSoftness = clamp( BlendSoftness2 + paint.w, 0.0001, 1 ) + baseAdjustment;
		float softness = baseSoftness + adjustment2;
		float2 zero = float2( HeightMapZeroPoint1, HeightMapZeroPoint2 );
		if ( !NewBlending ) zero += 0.5 * float2( baseAdjustment, adjustment2 );
		float2 heights = float2( h1.r, h2.r ) - zero;
		LayerSurface baseSurface = SampleLayerSurface( i, Normal1, uv1, UVSet1, TexCoordScale1, projection, g1, TexCoordRotation1,
			TextureNormalContrast1, TextureRoughnessContrast1, TextureRoughnessBrightness1 );
		if ( DetailNormal )
			baseSurface.normal = ApplyDetailNormal( i, baseSurface.normal, NormalDetail1, projection, UVSet1, TexCoordScale1,
				DetailUVSet1, DetailTexCoordScale1, DetailTexCoordCenter1, DetailTexCoordOffset1, DetailTexCoordRotation1, DetailTextureNormalContrast1 );
		float layer2 = paintedLayers.x;
		if ( DirectionalLayer2 )
			layer2 *= FacingMask( FacingDirection2, lerp( i.Normal, baseSurface.normal, FacingDirectionMaskNormalMapStrength2 ), FacingDirectionMaskSpread2, FacingDirectionMaskSoftness2 );
		float2 scale = float2( HeightMapScale1, HeightMapScale2 );
		float2 scaledHeight = heights * scale;
		float paintedHeight2 = 2 * layer2 - 1;
		float difference2 = scaledHeight.y + paintedHeight2 - scaledHeight.x * UnderlyingHeightMapInfluence2;
		float2 levels = 0;
		float w;
		if ( NewBlending )
			w = paintedLayers.x > 0 ? HeightBlendWeight( difference2, layer2, softness, lerp( 1.0, 2 * h2.r, MaskWithHeight2 ) ) : 0;
		else
			w = Weight( layer2, float2( baseSoftness, softness ), heights, scale, zero, MaskWithHeight2, levels );
		float mask1 = TintMask( h1.g, TintMaskContrast1, TintMaskBrightness1 );
		float mask2 = TintMask( h2.g, TintMaskContrast2, TintMaskBrightness2 );
		float3 modelTint = i.VertexTint.rgb;
		float4 color1 = EnvironmentColor( SampleLayer( i, Color1, uv1, UVSet1, TexCoordScale1, projection, g1 ), TextureColorTint1, mask1, AverageColor1, TextureColorContrast1, TextureColorBrightness1, TextureColorSaturation1, ColorCorrectionMode1 );
		color1.rgb = ApplyModelTint( color1.rgb, modelTint, mask1, ModelTint1 ? ModelTintAmount : 0 );
		float4 color2 = EnvironmentColor( SampleLayer( i, Color2, uv2, UVSet2, TexCoordScale2, projection, g2 ), TextureColorTint2, mask2, AverageColor2, TextureColorContrast2, TextureColorBrightness2, TextureColorSaturation2, ColorCorrectionMode2 );
		color2.rgb = ApplyModelTint( color2.rgb, modelTint, mask2, ModelTint2 ? ModelTintAmount : 0 );
		LayerSurface secondSurface = SampleLayerSurface( i, Normal2, uv2, UVSet2, TexCoordScale2, projection, g2, TexCoordRotation2,
			TextureNormalContrast2, TextureRoughnessContrast2, TextureRoughnessBrightness2 );
		if ( DetailNormal )
			secondSurface.normal = ApplyDetailNormal( i, secondSurface.normal, NormalDetail2, projection, UVSet2, TexCoordScale2,
				DetailUVSet2, DetailTexCoordScale2, DetailTexCoordCenter2, DetailTexCoordOffset2, DetailTexCoordRotation2, DetailTextureNormalContrast2 );
		if ( Layer2Border )
		{
			LayerBevel bevel = { BevelSpread2, BevelSoftness2, BevelCurve2, BevelOffset2, BevelStrength2, BevelLayerAmount2 };
			baseSurface.normal = BevelNormal( bevel, i.PositionFromOrigin, i.Normal, baseSurface.normal, levels, heights,
				difference2, layer2, w, max( abs( scale.x ), abs( scale.y ) ), softness );
			float2 edgeLevels = levels + BorderSoftness2 * float2( heights.x, -heights.y - 1 );
			float edge = NewBlending
				? HeightBlendBorder( difference2, layer2, max( abs( scale.x ), abs( scale.y ) ), BorderSpread2, BorderOffset2, softness + BorderSoftness2 )
				: BorderCoverage( edgeLevels, layer2, BorderSpread2, BorderOffset2, softness + BorderSoftness2 );
			if ( BorderTintMask2 ) edge *= lerp( mask1, mask2, w );
			float2 amount = edge * saturate( BorderLayerAmount2 * lerp( 1.0, 2 * h2.r, MaskWithHeight2 ) );
			if ( NewBlending ) amount = lerp( amount.x, amount.y, w );
			ApplyBorder( color1, color2, baseSurface.roughness, secondSurface.roughness, amount, BorderTint2, BorderMode2, UseBorderRoughness2, BorderRoughness2 );
		}
		snowCoverage = lerp( float( SnowLayer1 ), float( SnowLayer2 ), w > 0.05 ? w : 0 );
		float4 color = BlendLayerColor( color1, color2, w, ColorOverlay2, ColorReplace2 );
		float2 vertexColor = lerp( VertexColorLayer( VertexColorMode1, mask1 ),
			VertexColorLayer( VertexColorMode2, w > 0.05 ? mask2 : h2.g ), w );
		float upperWeight = 0;
		float thirdVertexColor = 0;
		float overlay = 0;
		if ( UseSharedOverlay ) overlay = lerp( OverlayStrength( 1, mask1 ), OverlayStrength( 2, mask2 ), w );
		float replace2 = NormalReplace2 * (NewBlending ? 1 : saturate( levels.y + zero.y - levels.x ));
		float3 normal = BlendLayerNormal( i.Normal, baseSurface.normal,
			secondSurface.normal, w, NormalCombine2, replace2 );
		float wetHeight = lerp( WetHeight( h1.r, HeightMapZeroPoint1, HeightMapScale1 ), WetHeight( h2.r, HeightMapZeroPoint2, HeightMapScale2 ), w > 0.05 ? w : 0 );
		float wetDarkening = lerp( WetnessDarkeningStrength1, WetnessDarkeningStrength2, w * ColorReplace2 );
		float ao1 = EnvironmentOcclusion( AlphaTest ? h1.b : color1.a, AmbientOcclusionLevels1 );
		float ao2 = EnvironmentOcclusion( AlphaTest ? h2.b : color2.a, AmbientOcclusionLevels2 );
		float3 channels = BlendSurfaceChannels( float3( ao1, baseSurface.roughness, Metalness1 ? h1.a : 0 ),
			float3( ao2, secondSurface.roughness, Metalness2 ? h2.a : 0 ), w,
			float3( AOCombine2, RoughnessCombine2, MetalnessCombine2 ), float3( AOReplace2, RoughnessReplace2, MetalnessReplace2 ) );
		if ( ThirdLayer )
		{
			float4 h3 = SampleHeight( i, Height3, uv3, UVSet3, TexCoordScale3, projection, g3 );
			float layer3 = paintedLayers.y;
			if ( DirectionalLayer3 )
				layer3 *= FacingMask( FacingDirection3, lerp( i.Normal, normal, FacingDirectionMaskNormalMapStrength3 ), FacingDirectionMaskSpread3, FacingDirectionMaskSoftness3 );
			float adjustment3 = adjustment2 + layerWeights.z * MipSoftness( Height3, uv3, h3.r * HeightMapScale3 );
			float softness3 = clamp( BlendSoftness3 + paint.w, 0.0001, 1 ) + adjustment3;
			float zero3 = HeightMapZeroPoint3 + ( NewBlending ? 0 : 0.5 * adjustment3 );
			float height3 = h3.r - zero3;
			float mask3 = TintMask( h3.g, TintMaskContrast3, TintMaskBrightness3 );
			float4 color3 = EnvironmentColor( SampleLayer( i, Color3, uv3, UVSet3, TexCoordScale3, projection, g3 ), TextureColorTint3, mask3, AverageColor3, TextureColorContrast3, TextureColorBrightness3, TextureColorSaturation3, ColorCorrectionMode3 );
			color3.rgb = ApplyModelTint( color3.rgb, modelTint, mask3, ModelTint3 ? ModelTintAmount : 0 );
			LayerSurface thirdSurface = SampleLayerSurface( i, Normal3, uv3, UVSet3, TexCoordScale3, projection, g3, TexCoordRotation3,
				TextureNormalContrast3, TextureRoughnessContrast3, TextureRoughnessBrightness3 );
			if ( DetailNormal )
				thirdSurface.normal = ApplyDetailNormal( i, thirdSurface.normal, NormalDetail3, projection, UVSet3, TexCoordScale3,
					DetailUVSet3, DetailTexCoordScale3, DetailTexCoordCenter3, DetailTexCoordOffset3, DetailTexCoordRotation3, DetailTextureNormalContrast3 );
			float w3;
			float replace3 = NormalReplace3;
			float bevelDifference = 0;
			float bevelScale = 0;
			float2 bevelLevels = 0;
			float2 bevelHeights = 0;
			if ( NewBlending )
			{
				float lowerWeight = w > 0.05 ? w : 0;
				float underlying = lerp( scaledHeight.x, max( scaledHeight.x, scaledHeight.y + paintedHeight2 ), lowerWeight );
				float difference = height3 * HeightMapScale3 + 2 * layer3 - 1 + max( paintedHeight2, 0 )
					- lerp( paintedHeight2 * lowerWeight, underlying, UnderlyingHeightMapInfluence3 );
				float heightMask = lerp( 1.0, 2 * h3.r, MaskWithHeight3 );
				w3 = paintedLayers.y > 0 ? HeightBlendWeight( difference, layer3, softness3, heightMask ) : 0;
				if ( Layer3Border )
				{
					bevelDifference = difference;
					bevelScale = max( abs( lerp( scale.x, scale.y, w ) ), abs( HeightMapScale3 ) );
					float edge = HeightBlendBorder( difference, layer3, bevelScale, BorderSpread3, BorderOffset3, softness3 + BorderSoftness3 );
					if ( BorderTintMask3 ) edge *= lerp( lerp( mask1, mask2, w ), mask3, w3 );
					float2 amount = saturate( BorderLayerAmount3 * heightMask );
					ApplyBorder( color, color3, channels.y, thirdSurface.roughness, edge * lerp( amount.x, amount.y, w3 ), BorderTint3, BorderMode3, UseBorderRoughness3, BorderRoughness3 );
				}
			}
			else
			{
				float span1 = HeightMapScale1 + baseSoftness;
				float span2 = HeightMapScale2 - softness;
				float span3 = HeightMapScale3 - softness3;
				if ( span2 == 0 ) span2 = 0.0001;
				if ( span3 == 0 ) span3 = 0.0001;
				float offset3 = lerp( -softness3, 0.0, layer3 ) + ( layer3 - zero.x ) * span1
					+ ( layer3 + zero3 - 1 ) * ( HeightMapScale3 + softness3 );
				float upperLevel = height3 * span3 + offset3;
				float lowerWeight = w > 0.05 ? w : 0;
				float lowerHeight = lerp( levels.x, heights.y * span2, lowerWeight );
				replace3 *= saturate( upperLevel + zero3 - lowerHeight );
				float heightMask = lerp( 1.0, 2 * h3.r, MaskWithHeight3 );
				w3 = ThreeLayerWeight( levels, lowerHeight, upperLevel, softness3, heightMask );
				if ( Layer3Border )
				{
					float lowerOffset = ( levels.y - heights.y * span2 ) * lowerWeight;
					bevelHeights = float2( lerp( heights.x, heights.y, w ), height3 );
					bevelLevels = float2( bevelHeights.x * lerp( span1, span2, w ) + lowerOffset, upperLevel );
					float lowerEdge = bevelLevels.x + bevelHeights.x * BorderSoftness3;
					float upperEdge = upperLevel - ( height3 + 1 ) * BorderSoftness3;
					float edge = BorderCoverage( float2( lowerEdge, upperEdge ), layer3, BorderSpread3, BorderOffset3, softness3 + BorderSoftness3 );
					if ( BorderTintMask3 ) edge *= lerp( lerp( mask1, mask2, w ), mask3, w3 );
					float2 amount = edge * saturate( BorderLayerAmount3 * heightMask );
					ApplyBorder( color, color3, channels.y, thirdSurface.roughness, amount, BorderTint3, BorderMode3, UseBorderRoughness3, BorderRoughness3 );
				}
			}
			upperWeight = w3;
			snowCoverage = lerp( snowCoverage, float( SnowLayer3 ), w3 > 0.05 ? w3 : 0 );
			wetHeight = lerp( wetHeight, WetHeight( h3.r, HeightMapZeroPoint3, HeightMapScale3 ), w3 > 0.05 ? w3 : 0 );
			wetDarkening = lerp( wetDarkening, WetnessDarkeningStrength3, w3 * ColorReplace3 );
			color = BlendLayerColor( color, color3, w3, ColorOverlay3, ColorReplace3 );
			float2 upperVertexColor = VertexColorLayer( VertexColorMode3, w3 > 0.05 ? mask3 : h3.g );
			vertexColor.x = lerp( vertexColor.x, upperVertexColor.x, w3 );
			vertexColor.y *= 1 - w3;
			thirdVertexColor = upperVertexColor.y * w3;
			if ( UseSharedOverlay ) overlay = lerp( overlay, OverlayStrength( 3, mask3 ), w3 );
			if ( Layer3Border )
			{
				LayerBevel bevel = { BevelSpread3, BevelSoftness3, BevelCurve3, BevelOffset3, BevelStrength3, BevelLayerAmount3 };
				normal = BevelNormal( bevel, i.PositionFromOrigin, i.Normal, normal, bevelLevels, bevelHeights,
					bevelDifference, layer3, w3, bevelScale, softness3 );
			}
			normal = BlendLayerNormal( i.Normal, normal, thirdSurface.normal, w3, NormalCombine3, replace3 );
			channels = BlendSurfaceChannels( channels, float3( EnvironmentOcclusion( AlphaTest ? h3.b : color3.a, AmbientOcclusionLevels3 ),
				thirdSurface.roughness, Metalness3 ? h3.a : 0 ), w3,
				float3( AOCombine3, RoughnessCombine3, MetalnessCombine3 ), float3( AOReplace3, RoughnessReplace3, MetalnessReplace3 ) );
		}

		if ( UseSharedOverlay && overlay > 0 )
		{
			float2 uv = LayerUv( ColorOverlayUVSet == 2 ? i.Uv2 : i.Uv, OverlayTexCoordScale, OverlayTexCoordCenter, OverlayTexCoordOffset, OverlayTexCoordRotation );
			float3 value = 2 * SampleLayer( i, SharedColorOverlay, uv, ColorOverlayUVSet, OverlayTexCoordScale, projection, LayerGradient( i, ColorOverlayUVSet, OverlayTexCoordScale, OverlayTexCoordRotation ) ).rgb - 1;
			float3 light = ( 1 - pow( 1 - max( value, 0 ), OverlayBrightnessContrast ) ) * OverlayBrightnessContrast;
			float3 dark = ( pow( 1 + min( value, 0 ), OverlayDarknessContrast ) - 1 ) * OverlayDarknessContrast;
			color.rgb *= lerp( 1.0, max( 0, 1 + light + dark ), overlay );
		}
		if ( SnowLayer1 || SnowLayer2 || SnowLayer3 )
		{
			float middleWeight = w * (1 - upperWeight);
			float baseGlint = SnowLayer1 ? SnowGlintStrength1 : 0;
			float middleGlint = SnowLayer2 ? SnowGlintStrength2 : 0;
			snowGlintWeight = lerp( lerp( baseGlint, middleGlint, middleWeight ), SnowLayer3 ? SnowGlintStrength3 : 0, upperWeight );
			float height = lerp( lerp( layerHeights.x, layerHeights.y, w ), layerHeights.z, upperWeight );
			snowGlintCell = float4( i.Position + worldSlope * height, length( fwidth( i.PositionFromOrigin ) ) );
		}
		float tintWeight = saturate( saturate( vertexColor.x ) * vertexColor.y + thirdVertexColor );
		o.Albedo = color.rgb * lerp( 1.0, ColorTint * i.Varyings.Tint.rgb, tintWeight );
		o.Normal = normalize( normal );
		o.Roughness = channels.y;
		o.Metalness = channels.z;
		o.AmbientOcclusion = channels.x;
		if ( Wetness && paint.z > 0 )
		{
			if ( NewBlending ) ApplyNewBlendWetness( i, o, paint.zw, wetHeight, wetDarkening );
			else if ( WetnessStrength + PuddleStrength > 0 ) ApplyWetness( i, o, paint.zw, wetHeight, wetDarkening );
		}
		o.Opacity = AlphaTest ? color.a : 1;
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
	}
}

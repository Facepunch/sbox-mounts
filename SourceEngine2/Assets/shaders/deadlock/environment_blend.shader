import sbox.surface.v1;

#include "lightmap.slangh"
#include "environment_layers.slangh"

public struct DeadlockBlendVaryings
{
	public float2 LightmapUv : TEXCOORD3;
	public float4 Paint : COLOR0;
	public float HasPaint : HAS_COLOR0;
	public float4 Weights : TEXCOORD4;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.Color ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" )]
public struct DeadlockEnvironmentBlend : ISurface
{
	typealias Varyings = DeadlockBlendVaryings;

	[Feature, ParameterKey( "LAYER_COUNT" )] bool ThirdLayer;
	[Feature, ParameterKey( "LAYER1_BIPLANAR" )] bool PlanarLayer1;
	[Feature, ParameterKey( "LAYER2_BIPLANAR" )] bool PlanarLayer2;
	[Feature, ParameterKey( "LAYER3_BIPLANAR" )] bool PlanarLayer3;
	[Feature, ParameterKey( "UV_OVERLAY" )] bool UvOverlay;
	[Feature] bool WorldOverlay;

	[Srgb] Texture2D Color1;
	Texture2D NormalRoughness1;
	Texture2D Packed1;
	[Color] float3 ColorTint1 = 1;
	int TextureColorTintMode1;
	float3 AlbedoContrastSaturationBrightness1 = 1;
	float3 AverageColor1;
	bool MaskColorTint1 = true;
	bool MaskVertexColorTint1 = true;
	bool ModelTint1 = true;
	[ParameterKey( "g_fVertexColorStrength1" )] float VertexColorStrength1 = 1;
	[ParameterKey( "g_fLayerNormalStrength1" )] float LayerNormalStrength1 = 1;
	[ParameterKey( "g_fLayerSelfIllumScale1" )] float LayerSelfIllumScale1 = 1;
	[Color] float3 LayerSelfIllumTint1 = 1;
	float2 LayerRoughnessContrastBrightness1 = float2( 1, 0 );
	float2 LayerTintMaskContrastBrightness1 = float2( 1, 0 );
	float2 LayerMetalnessContrastBrightness1 = float2( 1, 0 );
	float4 ScaleRotationTranslation1 = float4( 1, 0, 0, 0 );
	float BiPlanarTiling1 = 196;

	[Srgb] Texture2D Color2;
	Texture2D NormalRoughness2;
	Texture2D Packed2;
	[Color] float3 ColorTint2 = 1;
	int TextureColorTintMode2;
	float3 AlbedoContrastSaturationBrightness2 = 1;
	float3 AverageColor2;
	bool MaskColorTint2 = true;
	bool MaskVertexColorTint2 = true;
	bool ModelTint2 = true;
	[ParameterKey( "g_fVertexColorStrength2" )] float VertexColorStrength2 = 1;
	[ParameterKey( "g_fLayerNormalStrength2" )] float LayerNormalStrength2 = 1;
	[ParameterKey( "g_fLayerSelfIllumScale2" )] float LayerSelfIllumScale2 = 1;
	[Color] float3 LayerSelfIllumTint2 = 1;
	float2 LayerRoughnessContrastBrightness2 = float2( 1, 0 );
	float2 LayerTintMaskContrastBrightness2 = float2( 1, 0 );
	float2 LayerMetalnessContrastBrightness2 = float2( 1, 0 );
	float4 ScaleRotationTranslation2 = float4( 1, 0, 0, 0 );
	float BiPlanarTiling2 = 196;
	Texture2D RevealMask2;
	float RevealOffset2;
	float RevealSoftness2 = 0.125;
	bool RevealInvert2;
	bool RevealUseSecondaryUv2;
	float4 RevealScaleRotationTranslation2 = float4( 1, 0, 0, 0 );
	bool BorderEffects2;
	float2 BorderWidth2 = 0.125;
	float2 BorderSoftness2 = 0.5;
	float2 BorderLayerAmount2 = 1;
	int BorderBlendMode2;
	[Color] float4 BorderTint2 = float4( 0.5, 0.5, 0.5, 1 );
	float BorderRoughnessStrength2;
	float BorderRoughness2 = 0.5;

	[Srgb] Texture2D Color3;
	Texture2D NormalRoughness3;
	Texture2D Packed3;
	[Color] float3 ColorTint3 = 1;
	int TextureColorTintMode3;
	float3 AlbedoContrastSaturationBrightness3 = 1;
	float3 AverageColor3;
	bool MaskColorTint3 = true;
	bool MaskVertexColorTint3 = true;
	bool ModelTint3 = true;
	[ParameterKey( "g_fVertexColorStrength3" )] float VertexColorStrength3 = 1;
	[ParameterKey( "g_fLayerNormalStrength3" )] float LayerNormalStrength3 = 1;
	[ParameterKey( "g_fLayerSelfIllumScale3" )] float LayerSelfIllumScale3 = 1;
	[Color] float3 LayerSelfIllumTint3 = 1;
	float2 LayerRoughnessContrastBrightness3 = float2( 1, 0 );
	float2 LayerTintMaskContrastBrightness3 = float2( 1, 0 );
	float2 LayerMetalnessContrastBrightness3 = float2( 1, 0 );
	float4 ScaleRotationTranslation3 = float4( 1, 0, 0, 0 );
	float BiPlanarTiling3 = 196;
	Texture2D RevealMask3;
	float RevealOffset3;
	float RevealSoftness3 = 0.125;
	bool RevealInvert3;
	bool RevealUseSecondaryUv3;
	float4 RevealScaleRotationTranslation3 = float4( 1, 0, 0, 0 );
	bool BorderEffects3;
	float2 BorderWidth3 = 0.125;
	float2 BorderSoftness3 = 0.5;
	float3 BorderLayerAmount3 = 1;
	int BorderBlendMode3;
	[Color] float4 BorderTint3 = float4( 0.5, 0.5, 0.5, 1 );
	float BorderRoughnessStrength3;
	float BorderRoughness3 = 0.5;

	[Srgb] Texture2D ColorOverlay;
	Texture2D NormalRoughnessOverlay;
	Texture2D RevealOverlay;
	float4 OverlayScaleRotationTranslation = float4( 1, 0, 0, 0 );
	bool UseSecondaryUvForOverlay = true;
	float OverlayDarknessContrast = 1;
	float OverlayBrightnessContrast = 1;
	bool RevealOverlayInvert2;
	float RevealOverlayStrength2 = 1;
	int OverlayTintMask1;
	float OverlayStrength1 = 1;
	float OverlayNormalStrength1 = 1;
	float OverlayRoughnessStrength1;
	int OverlayTintMask2;
	float OverlayStrength2 = 1;
	float OverlayNormalStrength2 = 1;
	float OverlayRoughnessStrength2;
	int OverlayTintMask3;
	float OverlayStrength3 = 1;
	float OverlayNormalStrength3 = 1;
	float OverlayRoughnessStrength3;

	[Srgb] Texture2D ColorWorldOverlay;
	float WorldOverlayTiling = 512;
	float WorldOverlayBrightnessContrast = 1;
	float WorldOverlayDarknessContrast = 1;
	int WorldOverlayTintMask1 = 1;
	float WorldOverlayStrength1 = 1;
	int WorldOverlayTintMask2 = 1;
	float WorldOverlayStrength2 = 1;
	int WorldOverlayTintMask3 = 1;
	float WorldOverlayStrength3 = 1;

	LayerSettings Settings1()
	{
		LayerSettings s;
		s.ColorTint = ColorTint1;
		s.ColorTintMode = TextureColorTintMode1;
		s.ContrastSaturationBrightness = AlbedoContrastSaturationBrightness1;
		s.AverageColor = AverageColor1;
		s.RoughnessAdjustment = LayerRoughnessContrastBrightness1;
		s.TintMaskAdjustment = LayerTintMaskContrastBrightness1;
		s.MetalnessAdjustment = LayerMetalnessContrastBrightness1;
		s.NormalStrength = LayerNormalStrength1;
		s.SelfIllumScale = LayerSelfIllumScale1;
		s.SelfIllumTint = LayerSelfIllumTint1;
		s.MaskColorTint = MaskColorTint1;
		s.MaskVertexColorTint = MaskVertexColorTint1;
		s.ModelTint = ModelTint1;
		s.VertexColorStrength = VertexColorStrength1;
		return s;
	}

	LayerSettings Settings2()
	{
		LayerSettings s;
		s.ColorTint = ColorTint2;
		s.ColorTintMode = TextureColorTintMode2;
		s.ContrastSaturationBrightness = AlbedoContrastSaturationBrightness2;
		s.AverageColor = AverageColor2;
		s.RoughnessAdjustment = LayerRoughnessContrastBrightness2;
		s.TintMaskAdjustment = LayerTintMaskContrastBrightness2;
		s.MetalnessAdjustment = LayerMetalnessContrastBrightness2;
		s.NormalStrength = LayerNormalStrength2;
		s.SelfIllumScale = LayerSelfIllumScale2;
		s.SelfIllumTint = LayerSelfIllumTint2;
		s.MaskColorTint = MaskColorTint2;
		s.MaskVertexColorTint = MaskVertexColorTint2;
		s.ModelTint = ModelTint2;
		s.VertexColorStrength = VertexColorStrength2;
		return s;
	}

	LayerSettings Settings3()
	{
		LayerSettings s;
		s.ColorTint = ColorTint3;
		s.ColorTintMode = TextureColorTintMode3;
		s.ContrastSaturationBrightness = AlbedoContrastSaturationBrightness3;
		s.AverageColor = AverageColor3;
		s.RoughnessAdjustment = LayerRoughnessContrastBrightness3;
		s.TintMaskAdjustment = LayerTintMaskContrastBrightness3;
		s.MetalnessAdjustment = LayerMetalnessContrastBrightness3;
		s.NormalStrength = LayerNormalStrength3;
		s.SelfIllumScale = LayerSelfIllumScale3;
		s.SelfIllumTint = LayerSelfIllumTint3;
		s.MaskColorTint = MaskColorTint3;
		s.MaskVertexColorTint = MaskVertexColorTint3;
		s.ModelTint = ModelTint3;
		s.VertexColorStrength = VertexColorStrength3;
		return s;
	}

	static LayerMapping Mapping( SurfaceInput<Varyings> i, bool planar, float tiling, float4 transform )
	{
		if ( planar ) return PlanarMapping( i, tiling );
		return MeshMapping( i, transform );
	}

	static float SampleReveal( SurfaceInput<Varyings> i, MaterialTexture2D texture, bool secondary, float4 transform )
	{
		float2 uv = TransformUv( secondary ? i.Uv2 : i.Uv, transform );
		float2 dx = TransformGradient( secondary ? ddx( i.Uv2 ) : i.UvDdx, transform );
		float2 dy = TransformGradient( secondary ? ddy( i.Uv2 ) : i.UvDdy, transform );
		return i.SampleGrad( texture, uv, dx, dy ).r;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.Paint.rgb = lerp( 1.0, SrgbGammaToLinear( values.Paint.rgb ), values.HasPaint * values.Paint.a );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeWorld( i, i.Varyings.LightmapUv, lighting, o );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 tint = i.VertexTint.rgb * i.Varyings.Paint.rgb;
		float blend2 = i.Varyings.Weights.x;
		float blend3 = ThirdLayer ? i.Varyings.Weights.y : 0;
		if ( blend3 >= 1 ) blend2 = 0;
		blend2 = blend2 > 1e-5 ? blend2 : 0;
		blend3 = blend3 > 1e-5 ? blend3 : 0;

		LayerMapping overlay;
		if ( UvOverlay )
		{
			bool secondary = UseSecondaryUvForOverlay;
			overlay = MeshMapping( i, OverlayScaleRotationTranslation );
			if ( secondary || any( OverlayScaleRotationTranslation != float4( 1, 0, 0, 0 ) ) )
				overlay = DerivedMapping( i, TransformUv( secondary ? i.Uv2 : i.Uv, OverlayScaleRotationTranslation ),
					TransformGradient( secondary ? ddx( i.Uv2 ) : i.UvDdx, OverlayScaleRotationTranslation ),
					TransformGradient( secondary ? ddy( i.Uv2 ) : i.UvDdy, OverlayScaleRotationTranslation ) );
			float reveal = i.SampleGrad( RevealOverlay, overlay.Uv, overlay.UvDdx, overlay.UvDdy ).r;
			blend2 = saturate( blend2 + ( RevealOverlayInvert2 ? 1 - reveal : reveal ) * RevealOverlayStrength2 );
		}

		Layer layer1 = SampleLayer( i, Color1, NormalRoughness1, Packed1, Mapping( i, PlanarLayer1, BiPlanarTiling1, ScaleRotationTranslation1 ), Settings1(), tint );
		Layer layer2 = SampleLayer( i, Color2, NormalRoughness2, Packed2, Mapping( i, PlanarLayer2, BiPlanarTiling2, ScaleRotationTranslation2 ), Settings2(), tint );
		float threshold2 = RevealThreshold( SampleReveal( i, RevealMask2, RevealUseSecondaryUv2, RevealScaleRotationTranslation2 ), RevealInvert2, RevealOffset2, RevealSoftness2 );
		if ( BorderEffects2 && blend2 > 0 )
		{
			float3 amount = BorderAmount( blend2, threshold2, BorderWidth2, BorderSoftness2, float3( BorderLayerAmount2, 0 ) );
			layer1.ApplyBorder( BorderTint2, BorderBlendMode2, BorderRoughness2, BorderRoughnessStrength2, amount.x );
			layer2.ApplyBorder( BorderTint2, BorderBlendMode2, BorderRoughness2, BorderRoughnessStrength2, amount.y );
		}

		Layer layer3 = layer1;
		float threshold3 = 1;
		if ( ThirdLayer )
		{
			layer3 = SampleLayer( i, Color3, NormalRoughness3, Packed3, Mapping( i, PlanarLayer3, BiPlanarTiling3, ScaleRotationTranslation3 ), Settings3(), tint );
			threshold3 = RevealThreshold( SampleReveal( i, RevealMask3, RevealUseSecondaryUv3, RevealScaleRotationTranslation3 ), RevealInvert3, RevealOffset3, RevealSoftness3 );
			if ( BorderEffects3 && blend3 > 0 )
			{
				float3 amount = BorderAmount( blend3, threshold3, BorderWidth3, BorderSoftness3, BorderLayerAmount3 );
				layer1.ApplyBorder( BorderTint3, BorderBlendMode3, BorderRoughness3, BorderRoughnessStrength3, amount.x );
				layer2.ApplyBorder( BorderTint3, BorderBlendMode3, BorderRoughness3, BorderRoughnessStrength3, amount.y );
				layer3.ApplyBorder( BorderTint3, BorderBlendMode3, BorderRoughness3, BorderRoughnessStrength3, amount.z );
			}
		}

		if ( WorldOverlay )
		{
			float3 factor = OverlayFactor( SampleBiplanar( i, ColorWorldOverlay, WorldOverlayTiling ), WorldOverlayDarknessContrast, WorldOverlayBrightnessContrast );
			layer1.ApplyOverlay( factor, WorldOverlayTintMask1, WorldOverlayStrength1 );
			layer2.ApplyOverlay( factor, WorldOverlayTintMask2, WorldOverlayStrength2 );
			if ( ThirdLayer ) layer3.ApplyOverlay( factor, WorldOverlayTintMask3, WorldOverlayStrength3 );
		}

		if ( UvOverlay )
		{
			float3 factor = OverlayFactor( i.SampleGrad( ColorOverlay, overlay.Uv, overlay.UvDdx, overlay.UvDdy ).rgb, OverlayDarknessContrast, OverlayBrightnessContrast );
			float3 surface = i.SampleGrad( NormalRoughnessOverlay, overlay.Uv, overlay.UvDdx, overlay.UvDdy ).rgb;
			float3 normal = NormalOffset( surface.rg, overlay );
			float roughness = surface.b * 2 - 1;
			layer1.ApplyOverlay( factor, OverlayTintMask1, OverlayStrength1 );
			layer1.ApplyOverlaySurface( normal, roughness, OverlayTintMask1, OverlayNormalStrength1, OverlayRoughnessStrength1 );
			layer2.ApplyOverlay( factor, OverlayTintMask2, OverlayStrength2 );
			layer2.ApplyOverlaySurface( normal, roughness, OverlayTintMask2, OverlayNormalStrength2, OverlayRoughnessStrength2 );
			if ( ThirdLayer )
			{
				layer3.ApplyOverlay( factor, OverlayTintMask3, OverlayStrength3 );
				layer3.ApplyOverlaySurface( normal, roughness, OverlayTintMask3, OverlayNormalStrength3, OverlayRoughnessStrength3 );
			}
		}

		layer1.Blend( layer2, RevealWeight( blend2, threshold2, RevealSoftness2 ) );
		if ( ThirdLayer ) layer1.Blend( layer3, RevealWeight( blend3, threshold3, RevealSoftness3 ) );
		layer1.Resolve( i, o );
	}
}

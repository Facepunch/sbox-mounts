import sbox.surface.v1;

#include "lightmap.slangh"
#include "environment_layers.slangh"

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" )]
public struct EnvironmentLayer : ISurface
{
	typealias Varyings = WorldVaryings;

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
	[Feature] bool WorldOverlay;
	[Srgb] Texture2D ColorWorldOverlay;
	float WorldOverlayTiling = 512;
	float WorldOverlayBrightnessContrast = 1;
	float WorldOverlayDarknessContrast = 1;
	float WorldOverlayStrength1 = 1;
	bool WorldOverlayUseTintMask1 = true;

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

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.Paint.rgb = EnvironmentPaint( values );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeWorld( i, lighting, o );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 tint = i.VertexTint.rgb * i.Varyings.Paint.rgb;
		Layer layer = SampleLayer( i, Color1, NormalRoughness1, Packed1, MeshMapping( i, ScaleRotationTranslation1 ), Settings1(), tint );
		if ( WorldOverlay )
		{
			float3 factor = OverlayFactor( SampleBiplanar( i, ColorWorldOverlay, WorldOverlayTiling ), WorldOverlayDarknessContrast, WorldOverlayBrightnessContrast );
			layer.ApplyOverlay( factor, WorldOverlayUseTintMask1 ? 1 : 0, WorldOverlayStrength1 );
		}
		layer.Resolve( i, o );
	}
}

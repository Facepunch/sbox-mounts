import sbox.surface.v1;
#include "environment_color.slangh"
#include "surface_layers.slangh"

SamplerState BorderUWrapV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( BORDER ); AddressV( WRAP ); >;
SamplerState ClampUWrapV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( CLAMP ); AddressV( WRAP ); >;

// The per-light hook uses the sampled color only for direct backlighting.
static float3 directBacklightColor;

public struct FoliagePaint
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Foliage : ISurface
{
	typealias Varyings = FoliagePaint;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;
	[Srgb] Texture2D TransmissiveColor;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DoNotCastShadows;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, ParameterKey( "TransmissiveBackfaceNdotl" )] bool Backlight;
	[Feature] bool UseAlbedoForTransmissive;
	[Feature] bool DisableTransmissiveShadows;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float3 TextureColorCorrectionTint = 1;
	float TextureColorContrast = 1;
	float TextureColorBrightness = 1;
	float TextureColorSaturation = 1;
	float3 AverageColor;
	float3 AverageTransmissiveColor;
	bool ApplyColorCorrectionToTransmissiveColor;
	float TextureNormalContrast = 1;
	float2 TexCoordScrollSpeed;
	float TextureRoughnessBrightness = 1;
	float TextureRoughnessContrast = 1;
	float AlphaTestReference = 0.5;
	float AlphaBoostDistance = 20000;
	float AlphaBoostStrength = 3;
	float GrazingAngleMask;
	float AntiAliasedEdgeStrength = 1;
	float HeightGradientAmount;
	float HeightGradientPower = 1;
	float VertexAmbientOcclusionAmount;
	float VertexAmbientOcclusionPower = 1;

	bool FogEnabled = true;

	float3 CorrectColor( float3 color, float3 average )
	{
		float3 corrected;
		return CorrectTextureColor( color, TextureColorCorrectionTint, average, TextureColorContrast,
			TextureColorBrightness, TextureColorSaturation, corrected );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		i.Uv += TexCoordScrollSpeed * i.Time;
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateFoliage( i, o, ClampSampler );
		else if ( TextureAddressModeU == 3 && TextureAddressModeV == 0 )
			EvaluateFoliage( i, o, BorderUWrapV );
		else if ( TextureAddressModeU == 4 && TextureAddressModeV == 0 )
		{
			// Mirror once reflects negative U, then samples the edge beyond either end.
			if ( i.Uv.x < 0 )
			{
				i.Uv.x = -i.Uv.x;
				i.UvDdx.x = -i.UvDdx.x;
				i.UvDdy.x = -i.UvDdy.x;
			}
			EvaluateFoliage( i, o, ClampUWrapV );
		}
		else
			EvaluateFoliage( i, o, g_MaterialFiltering );
	}

	void EvaluateFoliage( SurfaceInput<Varyings> i, inout SurfaceOutput o, SamplerState filtering )
	{
		o.Fog = FogEnabled;
		float4 color = i.Sample( Color, i.Uv, filtering );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv, filtering ).r : 1.0;
		o.Albedo = max( 0, CorrectColor( color.rgb * lerp( 1.0, tint, tintMask ), AverageColor ) );

		float3 packed = i.Sample( Normal, i.Uv, filtering ).rgb;
		// Contrast-adjusted foliage normals use the original tangent V on front faces.
		if ( TextureNormalContrast != 1 && !( RenderBackfaces && !DontFlipBackfaceNormals && !i.FrontFace ) )
			i.TangentV = -i.TangentV;
		if ( DontFlipBackfaceNormals && !i.FrontFace ) i.Normal = -i.Normal;
		o.Normal = EnvironmentNormal( i, packed.rg, 0, TextureNormalContrast );
		o.Roughness = saturate( ( ( packed.b - 0.5 ) * TextureRoughnessContrast + 0.5 ) * TextureRoughnessBrightness );
		float vertexAo = pow( clamp( i.Varyings.Color.a, 0.001, 1.0 ), VertexAmbientOcclusionPower );
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv, filtering ).r * lerp( 1.0, vertexAo, VertexAmbientOcclusionAmount );
		o.AmbientOcclusionDirectDiffuse = 0;
		o.DiffuseScale = 1.0 + HeightGradientAmount * pow( clamp( i.Varyings.Color.r, 0.001, 1.0 ), HeightGradientPower );

		if ( AlphaTest )
		{
			float grazing = pow( max( abs( dot( i.View, i.FaceNormal ) ), 1e-6 ), GrazingAngleMask );
			float boost = lerp( 1.0, AlphaBoostStrength, saturate( i.ViewDistance / max( AlphaBoostDistance, 0.001 ) ) );
			o.Opacity = color.a * grazing * boost;
			o.AlphaTestReference = AlphaTestReference;
			o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		}

		if ( Backlight )
		{
			directBacklightColor = o.Albedo;
			if ( !UseAlbedoForTransmissive )
			{
				float3 transmission = i.Sample( TransmissiveColor, i.Uv, filtering ).rgb;
				if ( ApplyColorCorrectionToTransmissiveColor )
					transmission = CorrectColor( transmission, AverageTransmissiveColor );
				directBacklightColor = transmission * tint;
			}
		}
	}

	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( !Backlight ) return 0;
		float3 normal = DontFlipBackfaceNormals && !i.FrontFace ? -i.Normal : i.Normal;
		float back = saturate( -dot( normal, light.Direction ) );
		float visibility = light.Sun && DisableTransmissiveShadows ? 1 : light.Visibility;
		return directBacklightColor * light.Color * ( back * light.Attenuation * visibility );
	}
}

import sbox.surface.v1;
#include "surface_layers.slangh"
#include "environment_color.slangh"

public struct OverlayPaint
{
	public float2 Primary;
	public float4 Tint : COLOR0;
	public float HasColor : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Standard ), StreamWhen( Stream.Color, PaintVertexColors ), NoDepthWrite, DepthBias( 250, 0.5 ),
	ShaderFlag( "overlay" ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "PerVertexLighting" ),
	ShaderFlag( "AllowPerDrawCulling" ), ShaderFlagIf( "NeedsLightProbe", "Lit" ),
	ShaderFlagIf( "NoZPrepass", "BlendMode == 2" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct StaticOverlay : ISurface
{
	typealias Varyings = OverlayPaint;

	[Feature] bool PaintVertexColors;
	[Feature, Range( 0, 6 ), BlendMap( BlendMode.Opaque, BlendMode.Alpha, BlendMode.Opaque, BlendMode.Mod2x,
		BlendMode.Additive, BlendMode.Multiply, BlendMode.ModulateAdd ), AlphaTestMap( false, false, true )] int BlendMode;
	[Feature] bool Lit;
	[Feature] bool DoNotCastShadows;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;
	[Srgb, Opacity] Texture2D Color;
	[ParameterKey( "Color" ), Srgb( false )] Texture2D ColorLinear;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[ParameterKey( "Metalness" )] Texture2D MetalnessMap;
	[Srgb] Texture2D SelfIllumMask;
	[Color] float3 ColorTint = 1;
	float3 TextureColorCorrectionTint = 1;
	float3 AverageColor;
	float TextureColorContrast = 1;
	float TextureColorBrightness = 1;
	float TextureColorSaturation = 1;
	float TextureNormalContrast = 1;
	float TextureRoughnessContrast = 1;
	float TextureRoughnessBrightness = 1;
	bool MaskRoughnessAdjustmentsByTintMask;
	float ModelTintAmount = 1;
	float OpacityScale = 1;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	[Feature] bool TextureAnimation;
	[Feature, Range( 0, 2 )] int TextureAnimationMode;
	float2 AnimationGrid = 1;
	int NumAnimationCells = 1;
	float AnimationTimePerFrame = 0.1;
	float AnimationTimeOffset;
	float AnimationFrame;

	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;
	float3 SelfIllumTint = 1;
	float SelfIllumBrightness;
	float SelfIllumScale = 1;
	float SelfIllumAlbedoFactor = 1;
	float2 SelfIllumScrollSpeed;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout OverlayPaint paint )
	{
		if ( !PaintVertexColors || paint.HasColor == 0 ) paint.Tint = 1;
		float2 uv = RotateTextureUv( ( v.Uv - TexCoordCenter ) * TexCoordScale, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset;
		if ( TextureAnimation )
			uv = AnimatedTextureUv( uv, AnimationGrid, NumAnimationCells, TextureAnimationMode, AnimationFrame, v.Time + AnimationTimeOffset, AnimationTimePerFrame );
		paint.Primary = uv + TexCoordScrollSpeed * v.Time;
	}

	public void Evaluate( SurfaceInput<OverlayPaint> i, inout SurfaceOutput o )
	{
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateOverlay( i, o, ClampSampler );
		else
			EvaluateOverlay( i, o, g_MaterialFiltering );
	}

	void EvaluateOverlay( SurfaceInput<OverlayPaint> i, inout SurfaceOutput o, SamplerState filtering )
	{
		float2 uv = i.Varyings.Primary;
		float4 color = BlendMode == 3 ? i.Sample( ColorLinear, uv, filtering ) : i.Sample( Color, uv, filtering );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount ) * i.Varyings.Tint.rgb;
		float tintMask = Lit && UseTintMask ? i.Sample( TintMask, uv, filtering ).r : 1;
		float3 albedo = Lit ? color.rgb * lerp( 1, tint, tintMask ) : color.rgb;
		float3 corrected;
		float3 adjusted = CorrectTextureColor( albedo, TextureColorCorrectionTint, AverageColor,
			TextureColorContrast, TextureColorBrightness, TextureColorSaturation, corrected );
		o.Albedo = Lit ? lerp( albedo, adjusted, tintMask ) : adjusted * tint;
		o.Opacity = i.VertexTint.a * i.Varyings.Tint.a * ( BlendMode == 0 ? 1 : color.a ) * ( BlendMode == 0 || BlendMode == 2 ? 1 : OpacityScale );
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;
		o.Unlit = !Lit;
		o.Fog = FogEnabled;
		o.Additive = BlendMode == 4 || BlendMode == 6;
		o.OverlayMode = BlendMode == 3 || BlendMode == 5 || BlendMode == 6 ? BlendMode : 0;
		if ( Lit )
		{
			float3 packed = i.Sample( Normal, uv, filtering ).rgb;
			o.Normal = EnvironmentNormal( i, packed.rg, 0, TextureNormalContrast );
			float roughnessMask = MaskRoughnessAdjustmentsByTintMask ? tintMask : 1;
			float contrast = lerp( 1, TextureRoughnessContrast, roughnessMask );
			float brightness = lerp( 1, TextureRoughnessBrightness, roughnessMask );
			o.Roughness = saturate( ( (packed.b - 0.5) * contrast + 0.5 ) * brightness );
			o.Metalness = i.Sample( MetalnessMap, uv, filtering ).g;
			o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv, filtering ).r;
			float3 mask = i.Sample( SelfIllumMask, uv + frac( i.Time * SelfIllumScrollSpeed ), filtering ).rgb;
			o.Emission = mask * SrgbGammaToLinear( SelfIllumTint ) * exp2( SelfIllumBrightness ) * SelfIllumScale
				* lerp( 1, o.Albedo, SelfIllumAlbedoFactor );
		}
	}
}

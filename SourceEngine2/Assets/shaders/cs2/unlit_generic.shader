import sbox.surface.v1;
#include "texture_coordinates.slangh"
#include "surface_layers.slangh"

public struct UnlitPaint
{
	public float2 Primary;
	public float2 Secondary;
	public float4 Color : COLOR0;
	public float HasColor : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), ShaderFlagOf( "NoZPrepass", "DisableZPrepass" )]
public struct UnlitGeneric : ISurface
{
	typealias Varyings = UnlitPaint;

	[Feature, Range( 0, 6 ), BlendMap( BlendMode.Opaque, BlendMode.Alpha, BlendMode.Opaque, BlendMode.Mod2x, BlendMode.Additive, BlendMode.Multiply, BlendMode.ModulateAdd ), AlphaTestMap( false, false, true )] int BlendMode;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature] bool DisableZPrepass;
	[Feature, ParameterKey( "Twotexture" )] bool TwoTexture;
	[Feature] bool VertexColor;
	[Srgb, Opacity, ParameterKey( "Color" )] Texture2D BaseColor;
	[Srgb] Texture2D Color2;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;
	[Feature] bool TextureAnimation;
	[Feature, Range( 0, 2 )] int TextureAnimationMode;
	float2 AnimationGrid = 1;
	int NumAnimationCells = 1;
	float AnimationFrame;
	float AnimationTimeOffset;
	float AnimationTimePerFrame = 0.1;
	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float TexCoordRotation;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float2 Tex2CoordScale = 1;
	float2 Tex2CoordCenter = 0.5;
	float Tex2CoordRotation;
	float2 Tex2CoordOffset;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		if ( paint.HasColor == 0 ) paint.Color = 1;
		float2 uv = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation ) + TexCoordCenter + TexCoordOffset;
		if ( TextureAnimation )
			uv = AnimatedTextureUv( uv, AnimationGrid, NumAnimationCells, TextureAnimationMode, AnimationFrame, v.Time + AnimationTimeOffset, AnimationTimePerFrame );

		paint.Primary = uv + TexCoordScrollSpeed * v.Time;
		if ( TwoTexture ) paint.Secondary = SecondaryTextureUv( v.Uv, Tex2CoordScale, Tex2CoordCenter, Tex2CoordOffset, Tex2CoordRotation );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateUnlit( i, o, ClampSampler );
		else
			EvaluateUnlit( i, o, g_MaterialFiltering );
	}

	void EvaluateUnlit( SurfaceInput<Varyings> i, inout SurfaceOutput o, SamplerState filtering )
	{
		float4 color = i.SampleGrad( BaseColor, i.Varyings.Primary, i.VaryingsDdx.Primary, i.VaryingsDdy.Primary, filtering );
		if ( TwoTexture )
			color *= i.SampleGrad( Color2, i.Varyings.Secondary, i.VaryingsDdx.Secondary, i.VaryingsDdy.Secondary, filtering );

		float4 paint = VertexColor ? i.Varyings.Color : 1.0;
		float3 tint = lerp( 1.0, i.VertexTint.rgb, ModelTintAmount ) * SrgbGammaToLinear( ColorTint );
		float alpha = color.a * paint.a * pow( i.VertexTint.a, max( FadeExponent, 0.0001 ) );
		o.Unlit = true;
		o.Fog = FogEnabled;
		o.Albedo = color.rgb * tint * paint.rgb;
		o.AlphaTestReference = AlphaTestReference;
		o.Opacity = alpha * ( Translucent || BlendMode == 1 || BlendMode >= 3 ? OpacityScale : 1.0 );
		o.Additive = BlendMode == 4 || BlendMode == 6;
		o.OverlayMode = BlendMode == 3 || BlendMode == 5 || BlendMode == 6 ? BlendMode : 0;
	}
}

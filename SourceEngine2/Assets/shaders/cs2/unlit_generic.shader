import sbox.surface.v1;
#include "texture_coordinates.slangh"

public struct UnlitPaint
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color )]
public struct UnlitGeneric : ISurface
{
	typealias Varyings = UnlitPaint;

	[Feature, Range( 0, 6 ), BlendMap( BlendMode.Opaque, BlendMode.Alpha, BlendMode.Opaque, BlendMode.Mod2x, BlendMode.Additive, BlendMode.Multiply, BlendMode.ModulateAdd ), AlphaTestMap( false, false, true )] int BlendMode;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, ParameterKey( "Twotexture" )] bool TwoTexture;
	[Feature] bool VertexColor;
	[Srgb, Opacity] Texture2D Color;
	[Srgb] Texture2D Color2;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;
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
		if ( !any( paint.Color ) ) paint.Color = 1;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float s, c;
		sincos( radians( TexCoordRotation ), s, c );
		float2 uv = i.Uv * TexCoordScale - TexCoordCenter;
		uv = float2( c * uv.x - s * uv.y, s * uv.x + c * uv.y ) + TexCoordCenter + TexCoordOffset + TexCoordScrollSpeed * i.Time;
		float4 color = i.Sample( Color, uv );
		if ( TwoTexture )
			color *= i.Sample( Color2, SecondaryTextureUv( i.Uv, Tex2CoordScale, Tex2CoordCenter, Tex2CoordOffset, Tex2CoordRotation ) );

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

import sbox.surface.v1;

public struct EffectPaint
{
	public float4 Color : COLOR0;
	public float HasColor : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), NoDepthWrite,
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Effects : ISurface
{
	typealias Varyings = EffectPaint;

	[Feature, Range( 0, 1 ), BlendMap( BlendMode.Alpha, BlendMode.Additive )] int AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool DepthFeather;
	[Feature] bool DoNotCastShadows;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Srgb, Opacity] Texture2D Color;
	Texture2D TintMask;
	Texture2D Mask1;
	Texture2D Mask2;
	Texture2D Mask3;
	float2 TexCoordScrollSpeed;
	float2 Mask1Scale = 1;
	float2 Mask2Scale = 1;
	float2 Mask3Scale = 1;
	float2 Mask1PanSpeed;
	float2 Mask2PanSpeed;
	float2 Mask3PanSpeed;
	[Color] float3 ColorTint = 1;
	float ColorBoost = 1;
	float OpacityScale = 1;
	float FresnelExponent = 0.001;
	float FresnelFalloff = 1;
	float FresnelMin;
	float FresnelMax = 1;
	float FadeDistance = 1;
	float FadeFalloff = 1;
	float FadeMin;
	float FadeMax = 1;
	float FeatherDistance;
	float FeatherFalloff = 1;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		if ( paint.HasColor == 0 ) paint.Color = 1;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv + TexCoordScrollSpeed * i.Time;
		float4 color = i.Sample( Color, uv );
		float3 tint = SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb * i.Varyings.Color.rgb;
		float tintWeight = UseTintMask ? i.Sample( TintMask, uv ).r : 1.0;
		o.Albedo = color.rgb * lerp( 1.0, tint, tintWeight ) * ColorBoost;
		o.Unlit = true;
		o.Fog = FogEnabled;
		o.Additive = AdditiveBlend != 0;

		float mask = i.Sample( Mask1, uv * Mask1Scale + i.Time * Mask1PanSpeed ).r
			* i.Sample( Mask2, uv * Mask2Scale + i.Time * Mask2PanSpeed ).r
			* i.Sample( Mask3, uv * Mask3Scale + i.Time * Mask3PanSpeed ).r;
		float3 normal = DontFlipBackfaceNormals && !i.FrontFace ? -i.Normal : i.Normal;
		float facing = saturate( pow( saturate( dot( i.View, normal ) ), FresnelExponent ) * FresnelFalloff );
		float fade = lerp( FadeMin, FadeMax, saturate( i.ViewDistance / max( FadeDistance, 0.001 ) ) );
		o.Opacity = color.a * OpacityScale * i.VertexTint.a * i.Varyings.Color.a * mask
			* lerp( FresnelMin, FresnelMax, facing ) * pow( max( fade, 0.0 ), FadeFalloff );
		if ( DepthFeather )
		{
			float separation = distance( i.Position, i.ScenePosition );
			o.Opacity *= pow( saturate( separation / max( FeatherDistance, 0.001 ) ), FeatherFalloff );
		}
	}
}

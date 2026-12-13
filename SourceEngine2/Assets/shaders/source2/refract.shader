import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Translucent, Blend( BlendMode.Alpha ),
	ShaderFlag( "translucent" ), ShaderFlag( "bWantsFBCopyTexture" ), ShaderFlagOf( "renderbackfaces", "RenderBackfaces" )]
public struct Refract : ISurface
{
	Texture2D Normal;
	[Srgb] Texture2D RefractTint;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ScreenSampler;
	[Feature] bool TintTexture;
	[Feature] bool Blur;
	[Feature, TwoSided] bool RenderBackfaces;
	float2 TexCoordScale = 1;
	float RefractScale = 0.1;
	[Color] float3 ColorTint = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float4 distortion = i.SampleGrad( Normal, uv, dx, dy );
		float2 offset = ( distortion.rg * 2 - 1 ) * ( distortion.a * RefractScale );
		float2 screen = i.ScreenUv + offset;
		float2 texel = fwidth( i.ScreenUv );
		float3 tint = ColorTint;
		if ( TintTexture ) tint *= 2 * i.SampleGrad( RefractTint, uv, dx, dy ).rgb;
		o.Unlit = true;
		float3 background;
		if ( Blur )
		{
			float2 diagonal = float2( texel.x, -texel.y );
			background = 0.25 * (
				Background.SampleLevel( ScreenSampler, saturate( screen + texel ) * i.FrameBufferUvScale, 0 ).rgb +
				Background.SampleLevel( ScreenSampler, saturate( screen - texel ) * i.FrameBufferUvScale, 0 ).rgb +
				Background.SampleLevel( ScreenSampler, saturate( screen + diagonal ) * i.FrameBufferUvScale, 0 ).rgb +
				Background.SampleLevel( ScreenSampler, saturate( screen - diagonal ) * i.FrameBufferUvScale, 0 ).rgb );
		}
		else
			background = Background.SampleLevel( ScreenSampler, saturate( screen ) * i.FrameBufferUvScale, 0 ).rgb;
		o.Albedo = background * tint;
		o.Opacity = distortion.a;
	}
}

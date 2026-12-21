import sbox.surface.v1;
#include "parallax.slangh"

[VertexLayout( VertexLayout.Common ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct TwoLayerParallax : ISurface
{
	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	Texture2D NormalA;
	Texture2D NormalB;
	Texture2D Mask;
	[Feature] bool ClampUvChannel;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	[Sampler( Filter.Anisotropic, Address.Wrap, 8 )] SamplerState WrapSampler;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float2 FrontTexCoordScale = 1;
	float2 BackTexCoordScale = 1;
	float2 FrontTexCoordOffset;
	float2 BackTexCoordOffset;
	float FrontFaceDisplacement;
	float BackFaceDisplacement;
	float MetalnessA;
	float MetalnessB;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float MaterialATintAmount;
	float MaterialBTintAmount;
	float FadeExponent = 1;
	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		if ( ClampUvChannel ) Layers( i, o, ClampSampler );
		else Layers( i, o, WrapSampler );
	}

	void Layers( SurfaceInput i, inout SurfaceOutput o, SamplerState samplerState )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 slope = ParallaxSlope( i );
		float2 a = uv * FrontTexCoordScale + FrontTexCoordOffset + slope * FrontFaceDisplacement;
		float2 b = uv * BackTexCoordScale + BackTexCoordOffset + slope * BackFaceDisplacement;
		float mask = i.Sample( Mask, a, samplerState ).r;
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		float4 front = i.Sample( ColorA, a, samplerState );
		float4 back = i.Sample( ColorB, b, samplerState );
		o.Albedo = lerp( back.rgb * lerp( 1, tint, MaterialBTintAmount ), front.rgb * lerp( 1, tint, MaterialATintAmount ), mask );
		float3 normal = lerp( i.Sample( NormalB, b, samplerState ).rgb, i.Sample( NormalA, a, samplerState ).rgb, mask );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = lerp( MetalnessB, MetalnessA, mask );
		o.AmbientOcclusion = lerp( back.a, front.a, mask );
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
	}
}

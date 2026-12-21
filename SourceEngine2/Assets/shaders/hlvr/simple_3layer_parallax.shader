import sbox.surface.v1;
#include "parallax.slangh"

[VertexLayout( VertexLayout.Common ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct ThreeLayerParallax : ISurface
{
	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	[Srgb] Texture2D ColorC;
	Texture2D NormalA;
	Texture2D Masks;
	[Srgb] Texture2D EmissiveB;
	[Srgb] Texture2D EmissiveC;
	[Feature] bool ClampUvChannel;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	[Sampler( Filter.Anisotropic, Address.Wrap, 8 )] SamplerState WrapSampler;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float2 TexCoordScale0 = 1;
	float2 TexCoordScale1 = 1;
	float2 TexCoordScale2 = 1;
	float2 TexCoordOffset0;
	float2 TexCoordOffset1;
	float2 TexCoordOffset2;
	float Face0Displacement;
	float Face1Displacement;
	float Face2Displacement;
	float MetalnessA;
	float MetalnessB;
	float MetalnessC;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float Material0TintAmount;
	float Material1TintAmount;
	float Material2TintAmount;
	float Material1EmissiveLevel = 1;
	float Material2EmissiveLevel = 1;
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
		float2 a = uv * TexCoordScale0 + TexCoordOffset0 + slope * Face0Displacement;
		float2 b = uv * TexCoordScale1 + TexCoordOffset1 + slope * Face1Displacement;
		float2 c = uv * TexCoordScale2 + TexCoordOffset2 + slope * Face2Displacement;
		float4 front = i.Sample( ColorA, a, samplerState );
		float4 middle = i.Sample( ColorB, b, samplerState );
		float3 back = i.Sample( ColorC, c, samplerState ).rgb;
		float mask = i.Sample( Masks, a, samplerState ).r;
		float3 normal = i.Sample( NormalA, a, samplerState ).rgb;
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		float3 middleTint = lerp( 1, tint, Material1TintAmount );
		float3 backTint = lerp( 1, tint, Material2TintAmount );
		o.Albedo = lerp( lerp( back * backTint, middle.rgb * middleTint, middle.a ), front.rgb * lerp( 1, tint, Material0TintAmount ), mask );
		o.Emission = (1 - mask) * lerp( i.Sample( EmissiveC, c, samplerState ).rgb * backTint * Material2EmissiveLevel,
			i.Sample( EmissiveB, b, samplerState ).rgb * middleTint * Material1EmissiveLevel, middle.a );
		o.Metalness = lerp( lerp( MetalnessC, MetalnessB, middle.a ), MetalnessA, mask );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.AmbientOcclusion = front.a;
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
	}
}

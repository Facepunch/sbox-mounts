import sbox.surface.v1;

public struct LayerPaint
{
	public float4 Blend : TEXCOORD4;
	public float4 Edge : TEXCOORD5;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.VertexPaintTint ),
	ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct PaintedTwoWayBlend : ISurface
{
	typealias Varyings = LayerPaint;

	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	Texture2D NormalA;
	Texture2D NormalB;
	Texture2D Mask;
	Texture2D TintMask;
	[Feature] bool EnableTintMasks;
	[Feature] bool EnableAmbientOcclusion;
	[Feature, TwoSided] bool RenderBackfaces;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float2 TexCoordScale2 = 1;
	float MetalnessA;
	float MetalnessB;

	public void Vertex( inout WorldVertexInput v, inout LayerPaint paint )
	{
		// The second paint stream stores twice the transition width. Clamp before interpolation.
		paint.Edge.x = max( 0.5 * paint.Edge.x, 0.1 );
	}

	public void Evaluate( SurfaceInput<LayerPaint> i, inout SurfaceOutput o )
	{
		float2 uvA = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 uvB = uvA * TexCoordScale2;
		float2 dxA = i.UvDdx * TexCoordScale, dyA = i.UvDdy * TexCoordScale;
		float2 dxB = dxA * TexCoordScale2, dyB = dyA * TexCoordScale2;
		float mask = i.SampleGrad( Mask, uvB, dxB, dyB ).r;
		float softness = i.Varyings.Edge.x;
		float weight = smoothstep( saturate( mask - softness ), saturate( mask + softness ), i.Varyings.Blend.r );
		float4 a = i.SampleGrad( ColorA, uvA, dxA, dyA );
		float4 b = i.SampleGrad( ColorB, uvB, dxB, dyB );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float2 masks = EnableTintMasks ? i.SampleGrad( TintMask, uvA, dxA, dyA ).rg : float2( 1, 1 );
		o.Albedo = lerp( a.rgb * lerp( 1.0, tint, masks.x ), b.rgb * lerp( 1.0, tint, masks.y ), weight );
		float3 normal = lerp( i.SampleGrad( NormalA, uvA, dxA, dyA ).rgb, i.SampleGrad( NormalB, uvB, dxB, dyB ).rgb, weight );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Metalness = lerp( MetalnessA, MetalnessB, weight );
		o.AmbientOcclusion = EnableAmbientOcclusion ? lerp( a.a, b.a, weight ) : 1.0;
	}
}

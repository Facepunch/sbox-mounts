import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" )]
public struct BlendMask : ISurface
{
	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	Texture2D NormalA;
	Texture2D NormalB;
	Texture2D Mask;
	[Feature] bool EnableAmbientOcclusion;
	[Color] float3 ColorTint = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordScale2 = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	[ParameterKey( "g_BlendHeight" )] float BlendHeight;
	[ParameterKey( "g_BlendFalloff" )] float BlendFalloff;
	float BumpStrength = 1;
	float MetalnessA;
	float MetalnessB;
	float ModelTintAmount = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 uvB = uv * TexCoordScale2;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float mask = i.SampleGrad( Mask, uv, dx, dy ).r;
		float edge = max( BlendFalloff, 0.001 );
		float blend = smoothstep( BlendHeight - edge, BlendHeight + edge, mask );
		float4 a = i.SampleGrad( ColorA, uv, dx, dy );
		float4 b = i.SampleGrad( ColorB, uvB, dx * TexCoordScale2, dy * TexCoordScale2 );
		float4 color = lerp( a, b, blend );
		float3 normal = lerp( i.SampleGrad( NormalA, uv, dx, dy ).rgb, i.SampleGrad( NormalB, uvB, dx * TexCoordScale2, dy * TexCoordScale2 ).rgb, blend );
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		o.Normal = normalize( lerp( i.Normal, i.NormalFromHemiOctahedron( normal.rg ), BumpStrength ) );
		o.Roughness = normal.b;
		o.Metalness = lerp( MetalnessA, MetalnessB, blend );
		o.AmbientOcclusion = EnableAmbientOcclusion ? color.a : 1;
	}
}

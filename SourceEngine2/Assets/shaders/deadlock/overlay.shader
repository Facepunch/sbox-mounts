import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Translucent, Blend( BlendMode.Alpha ), NoDepthWrite, DepthBias( 250, 0.5 ),
	ShaderFlag( "overlay" ), ShaderFlag( "DoNotCastShadows" ), ShaderFlag( "NeedsLightProbe" )]
public struct Overlay : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D NormalRoughness;
	Texture2D SelfIllumTintMask;
	[Color] float3 ColorTint = 1;
	[Color] float3 SelfIllumTint = 1;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumScale;
	float2 AlbedoScrollSpeed;
	float2 AlbedoTexcoordUVOffset;
	float2 NormalAndRoughnessScrollSpeed;
	float2 NormalAndRoughnessTexcoordUVOffset;
	float2 SelfIllumScrollSpeed;
	float2 SelfIllumTexcoordOffset;
	float2 ColorTranslucencyInputRange = float2( 0, 1 );
	float2 ColorTranslucencyOutputRange = float2( 0, 1 );

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv + AlbedoTexcoordUVOffset + frac( AlbedoScrollSpeed * i.Time ) );
		float3 normal = i.Sample( NormalRoughness, i.Uv + NormalAndRoughnessTexcoordUVOffset + frac( NormalAndRoughnessScrollSpeed * i.Time ) ).rgb;
		float2 masks = i.Sample( SelfIllumTintMask, i.Uv + SelfIllumTexcoordOffset + frac( SelfIllumScrollSpeed * i.Time ) ).rg;
		float opacity = saturate( ( color.a - ColorTranslucencyInputRange.x ) / max( ColorTranslucencyInputRange.y - ColorTranslucencyInputRange.x, 0.0001 ) );
		o.Opacity = lerp( ColorTranslucencyOutputRange.x, ColorTranslucencyOutputRange.y, opacity ) * i.VertexTint.a;
		o.Albedo = color.rgb * lerp( 1.0, SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb, masks.g );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Emission = masks.r * SelfIllumScale * SrgbGammaToLinear( SelfIllumTint ) * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor );
	}
}

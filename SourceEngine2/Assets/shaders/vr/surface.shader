import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" )]
public struct LegacyVrSurface : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D Gloss;
	Texture2D MetalnessReflectance;
	Texture2D AmbientOcclusion;
	Texture2D SelfIllumMask;
	[Feature] bool ColorReflectance;
	[Feature] bool HasNormal;
	[Feature] bool SeparateGloss;
	[Feature] bool HasOcclusion;
	[Feature] bool IndirectTexturesUv2;
	[Feature] bool MetalnessTexture;
	[Feature] bool SelfIllum;
	[Feature] bool Specular;
	[Feature] bool Unlit;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Color] float3 ColorTint = 1;
	[Color] float3 SelfIllumTint = 1;
	float SelfIllumScale = 1;
	float OpacityScale = 1;
	float AlphaTestReference = 0.5;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float4 color = i.Sample( Color, uv );
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb;
		if ( HasNormal )
		{
			float4 normal = i.Sample( Normal, uv );
			o.Normal = i.NormalFromHemiOctahedron( normal.rg );
			float2 roughness = SeparateGloss ? i.Sample( Gloss, uv ).ag : normal.ba;
			o.Roughness = 0.5 * ( roughness.x + roughness.y );
		}
		o.Specular = Specular;
		if ( ColorReflectance ) o.SpecularScale = color.a;
		if ( MetalnessTexture ) o.Metalness = i.Sample( MetalnessReflectance, uv ).r;
		if ( HasOcclusion )
		{
			float2 aoUv = IndirectTexturesUv2 ? i.Uv2 : uv;
			o.AmbientOcclusion = i.SampleGrad( AmbientOcclusion, aoUv, ddx( aoUv ), ddy( aoUv ) ).r;
		}
		if ( SelfIllum ) o.Emission = o.Albedo * i.Sample( SelfIllumMask, uv ).rgb * SrgbGammaToLinear( SelfIllumTint ) * SelfIllumScale;
		o.Unlit = Unlit;
		o.Additive = AdditiveBlend;
		o.Opacity = AlphaTest || Translucent || AdditiveBlend ? color.a * OpacityScale * i.VertexTint.a : 1;
		o.AlphaTestReference = AlphaTestReference;
	}
}

// The game's materials for everything that is lit. Several maps can be packed in one texture, and separate maps replace its
// channels. What a material does not have is told by the Has fields.
import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct Warframe : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Pack;             // specular, colour, roughness and tint mask
	Texture2D Roughness;
	Texture2D Specular;
	Texture2D Opacity;
	Texture2D Normal;
	Texture2D TintMask;
	Texture2D Emissive;
	bool HasColor;
	bool HasPack;
	bool HasRoughness;
	bool HasSpecular;
	bool HasOpacity;
	bool HasEmissive;

	float3 DiffuseColor = 0.75;
	float RoughnessValue = 0.5;
	bool SpecularIsMetalness = true;
	float2 PackScale = 1;
	float AlphaTestReference = 0.5;

	int TintSource;             // 0 none, 1 the tint mask, 2 the quadrants of the pack map's alpha
	float3 BaseTint = 0.5;
	float3 Tint0 = 0.5;
	float3 Tint1 = 0.5;
	float3 Tint2 = 0.5;
	float3 Tint3 = 0.5;

	int EmissivePattern;        // 0 colours, 1 brightness in red, 2 a pattern in red and where it shows in green
	float3 EmissiveLow = 1;
	float3 EmissiveHigh = 1;
	float EmissiveScale = 1;

	float SampleQuadrant( SurfaceInput i, float2 quadrant )
	{
		// Stay half a texel away from the neighbouring quadrants, and use the unwrapped gradients.
		float2 texel = 1.0 / float2( Pack.Size() );
		float2 local = clamp( frac( i.Uv ), texel, 1 - texel );
		return i.SampleGrad( Pack, (local + quadrant) * 0.5, i.UvDdx * 0.5, i.UvDdy * 0.5 ).a;
	}

	// Tints are layered over a neutral 0.5, which leaves the colour unchanged.
	float3 Tint( SurfaceInput i )
	{
		float4 mask = 0;
		if ( TintSource == 1 )
			mask = i.Sample( TintMask, i.Uv );
		else if ( TintSource == 2 )
			mask = float4( SampleQuadrant( i, float2( 0, 0 ) ), SampleQuadrant( i, float2( 1, 0 ) ), SampleQuadrant( i, float2( 0, 1 ) ), SampleQuadrant( i, float2( 1, 1 ) ) );

		float3 tint = lerp( BaseTint, Tint0, mask.r );
		tint = lerp( tint, Tint1, mask.g );
		tint = lerp( tint, Tint2, mask.b );
		return lerp( tint, Tint3, mask.a ) * 2;
	}

	float3 Emission( SurfaceInput i )
	{
		float3 light = i.Sample( Emissive, i.Uv ).rgb;
		if ( EmissivePattern == 1 ) light = light.r * light.r;
		if ( EmissivePattern == 2 ) light = light.r * light.g;
		return light * lerp( EmissiveLow, EmissiveHigh, light ) * EmissiveScale;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float4 pack = i.SampleGrad( Pack, i.Uv * PackScale, i.UvDdx * PackScale, i.UvDdy * PackScale );
		float3 tint = Tint( i ) * i.VertexTint.rgb;

		float3 albedo = DiffuseColor;
		if ( HasColor ) albedo = color.rgb;
		else if ( HasPack ) albedo = SrgbGammaToLinear( pack.ggg );
		albedo *= tint;

		o.Roughness = HasRoughness ? i.Sample( Roughness, i.Uv ).r : HasPack ? pack.b : RoughnessValue;

		float specular = HasSpecular ? i.Sample( Specular, i.Uv ).r : HasPack ? pack.r : 0;
		if ( SpecularIsMetalness )
		{
			o.Metalness = specular;
		}
		else
		{
			// A specular level: metals reflect more than 4% and take their colour from it.
			specular = SrgbGammaToLinear( specular.xxx ).r;
			o.Metalness = saturate( (specular - 0.04) / 0.96 );
			albedo = lerp( albedo, specular * tint, o.Metalness );
		}
		o.Albedo = saturate( albedo );

		// Green points down, along the bitangent.
		o.Normal = i.ToWorld( ComputeNormalFromRGTexture( i.Sample( Normal, i.Uv ).rg ) );

		if ( HasEmissive ) o.Emission = Emission( i );

		o.Opacity = i.VertexTint.a;
		if ( AlphaTest || Translucent || AdditiveBlend ) o.Opacity *= HasOpacity ? i.Sample( Opacity, i.Uv ).r : HasColor ? color.a : 1;
		o.AlphaTestReference = AlphaTestReference;
		o.Additive = AdditiveBlend;
	}
}

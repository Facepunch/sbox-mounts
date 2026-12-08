import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct InfectedProp : ISurface
{
	[Input( Inputs.Masks, "Infected", 0, 0 ), InputSpace( Inputs.Masks, ColorSpace.Linear ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGBA, Inputs.Masks )] Texture2D Masks;
	[Srgb, Input( Inputs.Palette, "Infected", 0, 10 ), InputSpace( Inputs.Palette, ColorSpace.Srgb ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGB, Inputs.Palette )] Texture2D Palette;
	[Srgb, Input( Inputs.Detail, "Infected", 0, 20 ), InputSpace( Inputs.Detail, ColorSpace.Srgb ),
	 Pack( TextureFormat.BC7 ), Channel( Mask.RGBA, Inputs.Detail )] Texture2D Detail;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState PaletteFilter;

	float2 PaletteRows;
	float2 SheetOffset;
	float2 BloodRange;
	float3 BloodColor;
	float2 DetailParams;
	float3 PhongExponents;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 masks = i.Sample( Masks, i.Uv );
		float tint = masks.b * 2 - 1;
		float row = tint > 0 ? PaletteRows.x : PaletteRows.y;
		float3 palette = i.Sample( Palette, float2( ( masks.a * 255 + 0.5 ) / 256, row ), PaletteFilter ).rgb;
		float luminance = dot( palette, float3( 0.2126, 0.7152, 0.0722 ) );
		float3 color = lerp( luminance, palette, abs( tint ) );

		// R and G contain four independent wear and blood patterns in a 2x2 atlas.
		float2 wear = i.Sample( Masks, frac( i.Uv ) * 0.5 + SheetOffset ).rg * 2 - 1;
		float specular = saturate( -wear.r );
		if ( DetailParams.y > 0 )
		{
			float4 detail = i.Sample( Detail, i.Uv * DetailParams.x );
			float weight = saturate( wear.r * DetailParams.y );
			color = lerp( color, detail.rgb, weight );
			specular = lerp( specular, detail.a, weight );
		}
		float blood = smoothstep( BloodRange.x, BloodRange.y, saturate( wear.g ) );
		o.Albedo = lerp( color, BloodColor, blood ) * i.VertexTint.rgb;
		float exponent = lerp( lerp( PhongExponents.x, PhongExponents.y, saturate( tint ) ), PhongExponents.z, blood );
		o.Roughness = lerp( 1, pow( 2 / ( max( 0, exponent ) + 2 ), 0.25 ), max( specular, blood ) );
	}
}

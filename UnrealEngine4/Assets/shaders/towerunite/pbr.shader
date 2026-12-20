import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct TowerUnitePbr : ISurface
{
	[Feature] bool UseColorMap;
	[Feature] bool UseNormalMap;
	[Feature] bool UseEmissiveMap;
	[Feature] bool UseOpacityMap;
	[Feature, AlphaTest] bool UseAlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool UseTranslucent;
	[Feature, Blend( BlendMode.Additive )] bool UseAdditiveBlend;
	[Feature, TwoSided] bool UseTwoSided;
	[Feature] bool Unlit;

	[Srgb] Texture2D g_tColor;
	Texture2D g_tNormal;
	[Srgb] Texture2D g_tEmissive;
	Texture2D g_tOpacity;
	float3 g_vColorTint = float3( 1, 1, 1 );
	float3 g_vEmissiveColor = float3( 0, 0, 0 );
	float g_flEmissiveScale = 1;
	float g_flRoughness = 0.65;
	float g_flMetalness = 0;
	float g_flAlphaCutoff = 0.333;
	float g_flOpacity = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = float4( 1, 1, 1, 1 );
		if ( UseColorMap )
			color = i.Sample( g_tColor, i.Uv );

		o.Albedo = color.rgb * g_vColorTint * i.VertexTint.rgb;

		if ( UseNormalMap )
		{
			float3 normalTs = ComputeNormalFromRGTexture( i.Sample( g_tNormal, i.Uv ).rg );
			o.Normal = TransformNormal( normalize( normalTs ), i.Normal, i.TangentU, i.TangentV );
		}
		else
		{
			o.Normal = i.Normal;
		}

		o.Roughness = g_flRoughness;
		o.Metalness = g_flMetalness;

		float3 emissive = float3( 1, 1, 1 );
		if ( UseEmissiveMap )
			emissive = i.Sample( g_tEmissive, i.Uv ).rgb;
		o.Emission = emissive * g_vEmissiveColor * g_flEmissiveScale;

		float opacity = g_flOpacity;
		if ( UseOpacityMap )
			opacity *= i.Sample( g_tOpacity, i.Uv ).r;
		else if ( UseTranslucent || UseAlphaTest || UseAdditiveBlend )
			opacity *= color.a;

		o.Opacity = ( UseTranslucent || UseAlphaTest || UseAdditiveBlend ) ? opacity : 1;
		o.AlphaTestReference = g_flAlphaCutoff;
		o.Additive = UseAdditiveBlend;
		o.Unlit = Unlit;
	}
}

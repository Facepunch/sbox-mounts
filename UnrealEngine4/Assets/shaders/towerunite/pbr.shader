import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct TowerUnitePbr : ISurface
{
	[Feature] bool UseColorMap;
	[Feature] bool UseNormalMap;
	[Feature] bool UseEmissiveMap;
	[Feature] bool UseOpacityMap;
	[Feature] bool UseMaskMap;
	[Feature] bool UseRoughnessMap;
	[Feature] bool UseMetallicMap;
	[Feature] bool UseTintMask;
	[Feature] bool UseEnvCube;
	[Feature, AlphaTest] bool UseAlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool UseTranslucent;
	[Feature, Blend( BlendMode.Additive )] bool UseAdditiveBlend;
	[Feature, TwoSided] bool UseTwoSided;
	[Feature] bool Unlit;

	[Srgb] Texture2D g_tColor;
	Texture2D g_tNormal;
	[Srgb] Texture2D g_tEmissive;
	Texture2D g_tOpacity;
	Texture2D g_tMask;
	Texture2D g_tRough;
	Texture2D g_tMetal;
	Texture2D g_tTintMask;
	TextureCube g_tEnvCube;
	float g_flEnvStrength = 0;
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

		float3 tint = g_vColorTint;
		if ( UseTintMask )
		{
			float mask = i.Sample( g_tTintMask, i.Uv ).r;
			tint = lerp( float3( 1, 1, 1 ), g_vColorTint, mask );
		}
		o.Albedo = color.rgb * tint * i.VertexTint.rgb;

		if ( UseNormalMap )
		{
			float3 normalTs = ComputeNormalFromRGTexture( i.Sample( g_tNormal, i.Uv ).rg );
			o.Normal = TransformNormal( normalize( normalTs ), i.Normal, i.TangentU, i.TangentV );
		}
		else
		{
			o.Normal = i.Normal;
		}

		float roughness = g_flRoughness;
		float metalness = g_flMetalness;
		float occlusion = 1;
		if ( UseMaskMap )
		{
			float3 arm = i.Sample( g_tMask, i.Uv ).rgb;
			occlusion = arm.r;
			roughness *= arm.g;
			metalness = arm.b * g_flMetalness;
		}
		if ( UseRoughnessMap )
			roughness *= i.Sample( g_tRough, i.Uv ).r;
		if ( UseMetallicMap )
			metalness *= i.Sample( g_tMetal, i.Uv ).r;
		o.Roughness = saturate( roughness );
		o.Metalness = saturate( metalness );
		o.AmbientOcclusion = occlusion;

		float3 emissive = float3( 1, 1, 1 );
		if ( UseEmissiveMap )
			emissive = i.Sample( g_tEmissive, i.Uv ).rgb;
		o.Emission = emissive * g_vEmissiveColor * g_flEmissiveScale;
		if ( UseEnvCube )
		{
			float3 view = normalize( i.View );
			float3 normal = normalize( o.Normal );
			float3 reflected = reflect( -view, normal );
			float3 environment = i.Sample( g_tEnvCube, reflected ).rgb;
			float reflectivity = 0.25 + 0.75 * ( 1.0 - saturate( roughness ) );
			o.Emission += environment * g_flEnvStrength * reflectivity;
		}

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

// HEADER: Description = "Warframe material";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Transparency" );
Feature( F_TRANSLUCENT, 0..1, "Transparency" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	return FinalizeVertex( ProcessVertex( v ) );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#include "sbox/pixel.slangh"
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( DataMap, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tPack < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tRoughness < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tSpecular < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tOpacity < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tNormal < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tTintMask < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tEmissive < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
float g_flHasColor < Default( 0 ); >;
float g_flHasPack < Default( 0 ); >;
float g_flHasRoughness < Default( 0 ); >;
float g_flHasSpecular < Default( 0 ); >;
float g_flHasOpacity < Default( 0 ); >;
float g_flHasEmissive < Default( 0 ); >;
float3 g_vDiffuseColor < Default3( 0.75, 0.75, 0.75 ); >;
float g_flRoughness < Default( 0.5 ); >;
float g_flSpecularIsMetalness < Default( 1 ); >;
// 0 = none, 1 = tint mask texture, 2 = quadrants of the pack map's alpha
float g_flTintSource < Default( 0 ); >;
float3 g_vBaseTint < Default3( 0.5, 0.5, 0.5 ); >;
float2 g_vPackScale < Default2( 1, 1 ); >;
float3 g_vTint0 < Default3( 0.5, 0.5, 0.5 ); >;
float3 g_vTint1 < Default3( 0.5, 0.5, 0.5 ); >;
float3 g_vTint2 < Default3( 0.5, 0.5, 0.5 ); >;
float3 g_vTint3 < Default3( 0.5, 0.5, 0.5 ); >;
float g_flEmissiveIsMask < Default( 0 ); >;
float3 g_vEmissiveLow < Default3( 1, 1, 1 ); >;
float3 g_vEmissiveHigh < Default3( 1, 1, 1 ); >;
float g_flEmissiveScale < Default( 1 ); >;

float SampleQuadrant( float2 uv, float2 quadrant )
{
	// Stay half a texel away from the neighbouring quadrants, and use the unwrapped gradients.
	float2 size;
	g_tPack.GetDimensions( size.x, size.y );
	float2 local = clamp( frac( uv ), 1.0 / size, 1.0 - 1.0 / size );
	return g_tPack.SampleGrad( g_sWrap, (local + quadrant) * 0.5, ddx( uv ) * 0.5, ddy( uv ) * 0.5 ).a;
}

float4 SampleTintMask( float2 uv )
{
	if ( g_flTintSource > 1.5 )
		return float4( SampleQuadrant( uv, float2( 0, 0 ) ), SampleQuadrant( uv, float2( 1, 0 ) ), SampleQuadrant( uv, float2( 0, 1 ) ), SampleQuadrant( uv, float2( 1, 1 ) ) );
	return g_flTintSource > 0.5 ? g_tTintMask.Sample( g_sWrap, uv ) : 0;
}

// Tint colours are layered over a neutral 0.5 which leaves the colour unchanged.
float3 GetTint( float2 uv )
{
	float4 mask = SampleTintMask( uv );
	float3 tint = lerp( g_vBaseTint, g_vTint0, mask.r );
	tint = lerp( tint, g_vTint1, mask.g );
	tint = lerp( tint, g_vTint2, mask.b );
	return lerp( tint, g_vTint3, mask.a ) * 2;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float4 color = g_tColor.Sample( g_sWrap, uv );
	float4 pack = g_tPack.Sample( g_sWrap, uv * g_vPackScale );

	Material m = Material::Init( i );
	m.Albedo = g_flHasColor > 0.5 ? color.rgb : g_flHasPack > 0.5 ? SrgbGammaToLinear( pack.ggg ) : g_vDiffuseColor;
	m.Opacity = g_flHasOpacity > 0.5 ? g_tOpacity.Sample( g_sWrap, uv ).r : g_flHasColor > 0.5 ? color.a : 1;
	float3 tint = GetTint( uv );
	m.Albedo *= tint;

	m.Roughness = g_flHasRoughness > 0.5 ? g_tRoughness.Sample( g_sWrap, uv ).r : g_flHasPack > 0.5 ? pack.b : g_flRoughness;
	float specular = g_flHasSpecular > 0.5 ? g_tSpecular.Sample( g_sWrap, uv ).r : g_flHasPack > 0.5 ? pack.r : 0;
	if ( g_flSpecularIsMetalness > 0.5 || g_flHasSpecular + g_flHasPack < 0.5 )
	{
		m.Metalness = specular;
	}
	else
	{
		// A specular level: metals reflect more than 4% and take their colour from it.
		specular = SrgbGammaToLinear( specular.xxx ).r;
		m.Metalness = saturate( (specular - 0.04) / 0.96 );
		m.Albedo = lerp( m.Albedo, specular * tint, m.Metalness );
	}
	m.Albedo = saturate( m.Albedo );

	// Green points down, along the bitangent.
	float3 normal;
	normal.xy = g_tNormal.Sample( g_sWrap, uv ).rg * 2 - 1;
	normal.z = sqrt( saturate( 1 - dot( normal.xy, normal.xy ) ) );
	m.Normal = Vec3TsToWsNormalized( normal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.TextureCoords = uv;

	if ( g_flHasEmissive > 0.5 )
	{
		float3 emissive = g_tEmissive.Sample( g_sWrap, uv ).rgb;
		// Some have a pattern in one channel, and where it shows in the next.
		if ( g_flEmissiveIsMask > 1.5 ) emissive = emissive.r * emissive.g;
		else if ( g_flEmissiveIsMask > 0.5 ) emissive = emissive.r * emissive.r;
		m.Emission = emissive * lerp( g_vEmissiveLow, g_vEmissiveHigh, emissive ) * g_flEmissiveScale;
	}
	return ShadingModelStandard::Shade( i, m );
}
#endif

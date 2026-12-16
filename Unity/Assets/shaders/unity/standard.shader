// HEADER: Description = "Unity standard and unlit materials";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Transparency" );
Feature( F_TRANSLUCENT, 0..1, "Transparency" );
Feature( F_UNLIT, 0..1, "Rendering" );
Feature( F_WATER, 0..1, "Rendering" );
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vColor = v.vColor;
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_UNLIT, F_UNLIT, Sys( ALL ) );
StaticCombo( S_WATER, F_WATER, Sys( ALL ) );

#if S_TRANSLUCENT
	#define BLEND_MODE_ALREADY_SET
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif

#include "sbox/pixel.slangh"
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );
SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Color,0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Normal,0/,0/0", Default4( 1, 0.5, 1, 0.5 ) );
CreateInputTexture2D( EmissionMap, Srgb, 8, "None", "_color", "Emission,0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tEmission < Channel( RGBA, Box( EmissionMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

float4 g_vTexCoordTransform < Default4( 1, 1, 0, 0 ); >;
float4 g_vMainColor < Default4( 1, 1, 1, 1 ); >;
float4 g_vDepthColor < Default4( 0, 0, 0, 1 ); >;
float3 g_vEmission < Default3( 0, 0, 0 ); >;
float g_flNormalStrength < Default( 0 ); >;
float g_flMetalness < Default( 0 ); >;
float g_flRoughness < Default( 0.5 ); >;
float g_flAdditive < Default( 0 ); >;
float g_flVertexColor < Default( 0 ); >;

float3 UnpackNormal( float4 packed )
{
	float2 slope = float2( packed.r * packed.a, packed.g ) * 2 - 1;
	return float3( slope, sqrt( saturate( 1 - dot( slope, slope ) ) ) );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init( i );
	float2 uv = i.vTextureCoords.xy * g_vTexCoordTransform.xy + g_vTexCoordTransform.zw;

	#if S_WATER
		// Ripples move over the world rather than the mesh.
		float2 world = m.WorldPosition.xy / 39.37;
		float3 slope = UnpackNormal( g_tNormal.Sample( g_sWrap, world * 0.5 + g_flTime * 0.05 ) )
			+ UnpackNormal( g_tNormal.Sample( g_sWrap, world.yx * 0.35 - g_flTime * 0.04 ) );
		m.Normal = normalize( float3( slope.xy * g_flNormalStrength, slope.z ) * float3( 1, 1, m.Normal.z < 0 ? -1 : 1 ) );
		float facing = saturate( dot( normalize( g_vCameraPositionWs - m.WorldPosition ), m.Normal ) );
		float4 color = lerp( g_vMainColor, g_vDepthColor, facing );
		color.a = lerp( 0.95, 0.7, facing );
	#else
		float4 color = g_tColor.Sample( g_sWrap, uv ) * g_vMainColor;
		if ( g_flVertexColor > 0 ) color *= i.vColor;
		if ( g_flNormalStrength != 0 )
		{
			float3 slope = UnpackNormal( g_tNormal.Sample( g_sWrap, uv ) );
			slope.xy *= g_flNormalStrength;
			m.Normal = normalize( slope.x * i.vTangentUWs + slope.y * i.vTangentVWs + slope.z * m.Normal );
		}
	#endif

	m.Albedo = color.rgb * i.vVertexColor.rgb;
	m.Opacity = color.a;
	m.Metalness = g_flMetalness;
	m.Roughness = g_flRoughness;
	m.Emission = g_tEmission.Sample( g_sWrap, uv ).rgb * g_vEmission;

	#if S_UNLIT
		AdjustAlphaToCoverage( m );
		if ( DepthNormals::WantsDepthNormals() ) return DepthNormals::Output( m.Normal, 1, m.Opacity );
		float4 result = float4( m.Albedo + m.Emission, m.Opacity );
		if ( g_bFogEnabled )
		{
			if ( g_flAdditive > 0 ) result.a *= Fog::Transmittance( m.WorldPosition, i.vPositionSs.xy );
			else result.rgb = Fog::Apply( m.WorldPosition, i.vPositionSs.xy, result.rgb );
		}
	#else
		float4 result = ShadingModelStandard::Shade( m );
		if ( DepthNormals::WantsDepthNormals() ) return result;
	#endif

	#if S_TRANSLUCENT
		result.rgb *= result.a;
		if ( g_flAdditive > 0 ) result.a = 0;
	#endif
	return result;
}
#endif

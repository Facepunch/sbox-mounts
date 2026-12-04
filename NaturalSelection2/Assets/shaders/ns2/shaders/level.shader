//=============================================================================
// Port of NS2 core/shaders/Level.surface_shader
//
//     float4 albedo = tex2D(albedoMap, input.texCoord);
//     float shininess  = albedo.a * 20;
//     float glossiness = 20;
//     material.albedo    = albedo.rgb;
//     material.tsNormal  = DecodeNormal( tex2D(normalMap, input.texCoord) );
//     material.specular  = albedo.rgb * shininess;
//     material.gloss     = glossiness / 255.0;
//
// Spark's specular G-buffer is R8G8B8A8, so albedo.rgb * shininess saturates.
//=============================================================================

// HEADER: Description = "NS2 Level";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#ifndef S_ALPHA_TEST
#define S_ALPHA_TEST 0
#endif

#ifndef S_TRANSLUCENT
#define S_TRANSLUCENT 0
#endif

#include "sbox/shared.slangh"

#define CUSTOM_MATERIAL_INPUTS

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
#include "sbox/pixel.slangh"
#include "include/ns2.hlsl"

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( AlbedoMap, Linear, 8, "None",             "_color",  ",0/,0/0", Default4( 1.0, 1.0, 1.0, 0.0 ) );
CreateInputTexture2D( NormalMap, Linear, 8, "NormalizeNormals", "_normal", ",0/,0/0", Default3( 0.5, 0.5, 1.0 ) );

Texture2D g_tAlbedoMap < Channel( RGBA, Box( AlbedoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
Texture2D g_tNormalMap < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init();

	float4 albedo = Tex2DS( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy );
	float4 normal = Tex2DS( g_tNormalMap, g_sWrap, i.vTextureCoords.xy );

	float3 specular = saturate( albedo.rgb * ( albedo.a * 20.0 ) );

	Ns2ApplySpecularGloss( m, albedo.rgb, specular, 20.0 / 255.0 );

	m.Opacity = 1.0;
	m.AmbientOcclusion = 1.0;
	m.TintMask = 1.0;
	m.Normal = TransformNormal( Ns2DecodeNormal( normal ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = i.vTextureCoords.xy;

	return ShadingModelStandard::Shade( i, m );
}
#endif

//=============================================================================
// Port of NS2 ns2/shaders/model_alpha_double.surface_shader
//
//     <param name="alphaTest">true</param>
//     <param name="twoSided">true</param>
//
//     float4 specularGloss = tex2D(specularMap, input.texCoord);
//     material.albedo   = tex2D(albedoMap, input.texCoord).rgb;
//     material.tsNormal = DecodeNormal( tex2D(normalMap, input.texCoord) );
//     material.specular = specularGloss.rgb;
//     material.gloss    = specularGloss.a;
//     material.opacity  = tex2D(opacityMap, input.texCoord).r;
//     material.id       = 1 - (decals - 0.49);
//
// Model_alpha with twoSided. This is the first port to use that param, so the
// culling reasoning matters:
//
// Spark's Deferred.shader_template emits cull_mode = front by default and
// cull_mode = none under #ifdef PARAM_twoSided. Our importer's ConvertPosition
// maps (x, y, z) -> (z, x, y), taking NS2's right-handed axes onto s&box's
// left-handed ones. That mirror reverses triangle winding, which is why every
// other port cancels out to s&box's default back-face cull and needs no
// RenderState line at all. twoSided is the one case where handedness is
// irrelevant -- no culling is no culling either way -- so it is the only case
// where we must state it explicitly.
//
// material.id is also inverted here: 1 - (decals - 0.49). With the default
// decals = 1 that gives 0.49, which sits just under the 0.5 threshold that
// Deferred.hlsl's decal and wetness passes test against, so a default
// model_alpha_double surface takes neither. Inert in s&box regardless.
//=============================================================================

// HEADER: Description = "NS2 Model Alpha Double Sided";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#ifndef S_ALPHA_TEST
#define S_ALPHA_TEST 1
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
#include "include/alpha_test.hlsl"
#include "include/ns2.hlsl"

RenderState( CullMode, NONE );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( AlbedoMap,   Linear, 8, "None",             "_color",   ",0/,0/0", Default3( 1.0, 1.0, 1.0 ) );
CreateInputTexture2D( NormalMap,   Linear, 8, "NormalizeNormals", "_normal",  ",0/,0/0", Default3( 0.5, 0.5, 1.0 ) );
CreateInputTexture2D( SpecularMap, Linear, 8, "None",             "_spec",    ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
CreateInputTexture2D( OpacityMap,  Linear, 8, "None",             "_opacity", ",0/,0/0", Default3( 1.0, 1.0, 1.0 ) );

Texture2D g_tAlbedoMap   < Channel( RGBA, Box( AlbedoMap ),   Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
Texture2D g_tNormalMap   < Channel( RGBA, Box( NormalMap ),   Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
Texture2D g_tSpecularMap < Channel( RGBA, Box( SpecularMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
Texture2D g_tOpacityMap  < Channel( RGBA, Box( OpacityMap ),  Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

float g_flDecals < UiGroup( ",0/,0/0" ); Default1( 1.0 ); Range1( 0, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init();

	float2 uv = i.vTextureCoords.xy;

	float3 albedo = Tex2DS( g_tAlbedoMap, g_sWrap, uv ).rgb;
	float4 normal = Tex2DS( g_tNormalMap, g_sWrap, uv );
	float4 specularGloss = Tex2DS( g_tSpecularMap, g_sWrap, uv );

	m.Opacity = Tex2DS( g_tOpacityMap, g_sWrap, uv ).r;

	Ns2ApplySpecularGloss( m, albedo * i.vVertexColor.rgb, specularGloss.rgb, specularGloss.a );

	m.AmbientOcclusion = 1.0;
	m.TintMask = 1.0;
	m.Normal = TransformNormal( Ns2DecodeNormal( normal ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = uv;

	return Ns2ShadeAlphaTest( i, m, TextureDimensions2DS( g_tOpacityMap, 0 ) );
}
#endif

//=============================================================================
// Port of NS2 core/shaders/SkyBox.surface_shader
//
//     <input name="emissiveMap" type="texture" address="clamp" srgb="true"/>
//
//     float4 tex = tex2D(emissiveMap, input.texCoord);
//     material.albedo   = float3(0, 0, 0);
//     material.emissive = tex.rgb * input.color.rgb;
//     material.opacity  = tex.a * input.color.a;
//
// Unlike Emissive.surface_shader this writes albedo as well, so Spark runs it
// through the opaque WriteDeferred technique rather than the additive
// WriteEmissive one - a black surface that only contributes emissive light.
// Opacity lands in the unused G-buffer alpha, so it is pinned to 1 here.
//
// The emissive map is clamp addressed to stop the sky seams bleeding.
//=============================================================================

// HEADER: Description = "NS2 SkyBox";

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
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#define NS2_VERTEX_COLOR 1
#include "include/surface_vertex.hlsl"
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
#include "include/ns2.hlsl"

SamplerState g_sClamp < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_selfillum", ",0/,0/0", Default3( 0.0, 0.0, 0.0 ) );

Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init();

	float4 tex = Tex2DS( g_tEmissiveMap, g_sClamp, i.vTextureCoords.xy );

	m.Albedo = float3( 0.0, 0.0, 0.0 );
	m.Metalness = 0.0;
	m.Roughness = 1.0;
	m.Emission = Ns2SrgbToLinear( tex.rgb ) * i.vColor.rgb;
	m.Opacity = 1.0;
	m.AmbientOcclusion = 1.0;
	m.TintMask = 1.0;
	m.Normal = i.vNormalWs;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = i.vTextureCoords.xy;

	return ShadingModelStandard::Shade( i, m );
}
#endif

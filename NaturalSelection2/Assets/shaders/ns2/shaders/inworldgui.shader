//=============================================================================
// Port of NS2 core/shaders/InWorldGUI.surface_shader
//
//     material.emissive = tex2D(emissiveMap, input.texCoord).rgb;
//     material.refractionExclusion = 1.0f;
//     material.nonOpaqueVelocity = 1;
//
// The simplest surface in the game: an unlit emissive panel used for in-world
// GUI render targets (readyroom screens, the commander's holo displays).
//
// No opacity is written, so Spark's WriteEmissive technique blends it fully
// additively. refractionExclusion and nonOpaqueVelocity are render-pass hints
// with no s&box equivalent and no effect on shading.
//=============================================================================

// HEADER: Description = "NS2 In World GUI";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#ifndef S_ALPHA_TEST
#define S_ALPHA_TEST 0
#endif

#ifndef S_TRANSLUCENT
#define S_TRANSLUCENT 1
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
// Depth and blend state are set explicitly below. sbox_pixel.fxc installs its
// own translucent depth/blend state unless told not to, and a duplicate
// RenderState does not override the earlier one - it compiles to a different
// state entirely - so the guards are required, not just tidiness.
//
// S_TRANSLUCENT is also what emits BoolAttribute( translucent, true ), which
// is what puts the surface in the translucent pass. Without it the draw
// happens in the opaque pass, where the framebuffer copy and depth chain have
// not been resolved yet, and sampling them just smears the colour buffer.
#define DEPTH_STATE_ALREADY_SET 1
#define BLEND_MODE_ALREADY_SET 1
#ifndef S_TRANSLUCENT
#define S_TRANSLUCENT 1
#endif
#include "sbox/pixel.slangh"
#include "include/ns2.hlsl"

RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, ONE );
RenderState( BlendOp, ADD );
RenderState( SrcBlendAlpha, SRC_ALPHA );
RenderState( DstBlendAlpha, ONE );
RenderState( BlendOpAlpha, ADD );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_emissive", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );

Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emissive = Ns2SrgbToLinear( Tex2DS( g_tEmissiveMap, g_sWrap, i.vTextureCoords.xy ).rgb );
	return float4( emissive, 1.0 );
}
#endif

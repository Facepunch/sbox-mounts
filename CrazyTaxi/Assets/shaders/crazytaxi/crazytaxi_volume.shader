// crazytaxi_volume: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Crazy Taxi's shadow volumes: seen only by the stencil, which counts their faces";
// HEADER: Version = 1;
//
// The game (FUN_00409C00) draws each volume's front faces and then its back faces without colour or depth, adding one to
// the stencil for the first and taking one away for the second: what is left isn't zero where the scene is inside. The
// places' volumes (F_BEHIND) count the faces behind the scene, so the camera may be inside them; the vehicles' count
// those in front of it. crazytaxi_shade then darkens what was counted.

#include "sbox/pass.slangh"

Mode( Forward );

#include "sbox/common_features.slangh"
Feature( F_BEHIND, 0..1, "Rendering" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	return FinalizeVertex( ProcessVertex( i ) );
}

StaticCombo( S_BEHIND, F_BEHIND, Sys( ALL ) );

RenderState( CullMode, NONE );
RenderState( ColorWriteEnable0, 0 );
RenderState( DepthEnable, true );
RenderState( DepthWriteEnable, false );
#if ( S_BEHIND )
	// Depth is reversed: less is farther
	RenderState( DepthFunc, LESS );
#else
	RenderState( DepthFunc, GREATER_EQUAL );
#endif

RenderState( StencilEnable, true );
RenderState( StencilFunc, ALWAYS );
RenderState( StencilPassOp, INCR );
RenderState( BackStencilFunc, ALWAYS );
RenderState( BackStencilPassOp, DECR );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return 0;
}

// crazytaxi_shade: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Crazy Taxi's shadows: darkens the screen where its shadow volumes were counted";
// HEADER: Version = 1;
//
// The game (FUN_00498B20) lays one black quad of alpha 0x50 over the whole screen where the stencil isn't zero, so a
// shadowed pixel shows 175/255 of its value. That's a factor on display values; the frame here is linear, where the
// same factor is its 2.2 power.

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PixelInput
{
	float4 vPositionPs : SV_Position;
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xy, 0.0f, 1.0f );
	return o;
}

RenderState( CullMode, NONE );
RenderState( DepthEnable, false );
RenderState( DepthWriteEnable, false );

RenderState( BlendEnable, true );
RenderState( SrcBlend, ZERO );
RenderState( DstBlend, SRC_COLOR );
RenderState( BlendOp, ADD );

// Takes the count away as it goes, for whatever uses the stencil next
RenderState( StencilEnable, true );
RenderState( StencilRef, 0 );
RenderState( StencilFunc, NOT_EQUAL );
RenderState( BackStencilFunc, NOT_EQUAL );
RenderState( StencilPassOp, REPLACE );
RenderState( BackStencilPassOp, REPLACE );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return float4( pow( 175.0 / 255.0, 2.2 ).xxx, 1 );
}

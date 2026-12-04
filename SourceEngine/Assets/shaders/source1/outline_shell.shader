// HEADER: Description = "Source 1 model outline shell";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
#define S_TRANSLUCENT 1
#define CUSTOM_MATERIAL_INPUTS
#define BLEND_MODE_ALREADY_SET
#define DEPTH_STATE_ALREADY_SET
#define CULL_MODE_ALREADY_SET
#include "sbox/engine.slangh"

Mode( Forward );
BoolAttribute( DoNotCastShadows, true );
RenderState( CullMode, FRONT );
RenderState( DepthEnable, true );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );

float g_flSourceOutlineWidth < Default( 0.5 ); >;
float3 g_vSourceOutlineColor < Default3( 1, 1, 1 ); >;
float g_flSourceOutlineAlpha < Default( 1 ); >;

[shader( "vertex" )]
PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vPositionWs += normalize( i.vNormalWs ) * g_flSourceOutlineWidth;
	i.vPositionPs = Position3WsToPs( i.vPositionWs );
	return FinalizeVertex( i );
}

[shader( "pixel" )]
float4 MainPs( PixelInput i ) : SV_Target0
{
	return float4( g_vSourceOutlineColor, g_flSourceOutlineAlpha );
}

// HEADER: Description = "NS2 editor_background";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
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
#include "include/surface_vertex.hlsl"
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

float3 g_vColor1 < Default3( 0, 0, 0 ); >;
float3 g_vColor2 < Default3( 0, 0, 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	float f = i.vTextureCoords.xy.y;
	emission = pow( lerp( g_vColor1, g_vColor2, f ), 2.2 );
	return float4( emission, opacity );
}
#endif

// HEADER: Description = "NS2 undercity_fakeatmospherics";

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

float g_flDecals < Default1( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	float vup = 1 - i.vTextureCoords.xy.g;
	float vdown = i.vTextureCoords.xy.g;
	float gradient = saturate( vdown * vdown * vdown - 0.02 ) * saturate( vup * vup * vup );
	emission = gradient.rrr * 4;
	return float4( emission, opacity );
}
#endif

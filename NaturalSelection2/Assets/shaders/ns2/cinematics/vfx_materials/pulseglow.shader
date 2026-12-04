// HEADER: Description = "NS2 pulseglow";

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

float3 g_vGlowColor < Default3( 1, 1, 1 ); >;
float g_flFrequency < Default1( 1 ); >;
float g_flStartTime < Default1( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	float angle_intensity = 1.0 - saturate( dot( SparkViewVector( normalize( i.vNormalWs ) ), float3( 0, 0, -1 ) ) );
	float intensity = 0.5 - ( cos( ( g_flTime - g_flStartTime ) * 3.14159265 * 2 * g_flFrequency ) * 0.5 );
	intensity = intensity * intensity;
	emission = g_vGlowColor * intensity * angle_intensity;
	return float4( emission, opacity );
}
#endif

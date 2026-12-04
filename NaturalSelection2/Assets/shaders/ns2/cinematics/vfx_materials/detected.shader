// HEADER: Description = "NS2 detected";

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

CreateInputTexture2D( ScanMap, Linear, 8, "None", "_scanMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tScanMap < Channel( RGBA, Box( ScanMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flTimeDetected < Default1( 1.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( 2, 5, 5 );
	const float animationDuration = 2;
	float animationTime = g_flTime - g_flTimeDetected;
	float alpha = 1 - clamp( ( animationTime ) / animationDuration, 0, 1 );
	float3 scan = SampleSrgb( g_tScanMap, g_sWrap,
							  ( ( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz ).yzx / NS2_METRE ).y *
									  float2( 8, 8 ) +
								  float2( animationTime * 1, animationTime * -1 ) )
					  .rgb;
	emission = scan * alpha * 12;
	return float4( emission, opacity );
}
#endif

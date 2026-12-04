// HEADER: Description = "NS2 fade_blink";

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

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flBlinkAmount < Attribute( "Ns2BlinkAmount" ); Default1( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( 1, 0.2, 0 );
	float3 noise = Tex2DS( g_tNoiseMap, g_sWrap, i.vTextureCoords.xy * 2 + float2( g_flTime * 1, g_flTime * 1 ) ).rgb;
	opacity = g_flBlinkAmount;
	emission = -tint * g_flBlinkAmount * noise;
	return float4( emission, opacity );
}
#endif

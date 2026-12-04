// HEADER: Description = "NS2 storm_view";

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
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vPositionWs.xyz += i.vNormalWs * ( 40.0 * 0.004 );
	i.vPositionPs = Position3WsToPs( i.vPositionWs.xyz );
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flStartTime < Default1( 0.0 ); >;
float g_flIntensity < Default1( 1.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( 0.04, -0.02, 0.6 ) * g_flIntensity;
	float t = g_flTime - g_flStartTime;
	float3 noise2 =
		Tex2DS( g_tNoiseMap, g_sWrap, ( i.vTextureCoords.xy + float2( t * -0.25, t * -0.25 ) ) * float2( 8, 4 ) ).rgb;
	const float frequency = 3.14159;
	float amount = max( pow( sin( t * frequency ), 2 ) + 0.6 * pow( sin( t * frequency + 0.56 ), 2 ), 0 );
	emission = (noise2)*tint * amount;
	return float4( emission, opacity );
}
#endif

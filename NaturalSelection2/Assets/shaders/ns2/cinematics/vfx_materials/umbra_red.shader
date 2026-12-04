// HEADER: Description = "NS2 umbra_red";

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
	i.vPositionWs.xyz += i.vNormalWs * ( 40.0 * 0.08 );
	i.vPositionPs = Position3WsToPs( i.vPositionWs.xyz );
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flIntensity < Default1( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( 1, 0.0, 0.0 ) * 3;
	const float speed = 0.7;
	float3 noise =
		Tex2DS( g_tNoiseMap, g_sWrap, ( i.vTextureCoords.xy * 3 + float2( g_flTime * -0.8, g_flTime * 0.6 ) * speed ) )
			.rgb *
		.8;
	float3 noise2 =
		Tex2DS( g_tNoiseMap, g_sWrap, ( i.vTextureCoords.xy * 2 + float2( g_flTime * 0.6, g_flTime * -0.5 ) * speed ) )
			.rgb *
		.8;
	float fresnel = abs( SparkViewVector( normalize( i.vNormalWs ) ).y );
	emission = noise * noise2 * tint * g_flIntensity * fresnel;
	return float4( emission, opacity );
}
#endif

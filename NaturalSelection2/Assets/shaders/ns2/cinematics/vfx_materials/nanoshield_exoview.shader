// HEADER: Description = "NS2 nanoshield_exoview";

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
	float3 vSparkPosition : TEXCOORD14;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vSparkPosition = v.vPositionOs.yzx / 40.0;
	i.vPositionWs.xyz += i.vNormalWs * ( 40.0 * 0.01 );
	i.vPositionPs = Position3WsToPs( i.vPositionWs.xyz );
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

CreateInputTexture2D( GreebMap, Linear, 8, "None", "_greebMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tGreebMap < Channel( RGBA, Box( GreebMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( CircuitMap, Linear, 8, "None", "_circuitMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tCircuitMap < Channel( RGBA, Box( CircuitMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( 0.8, 5, 5 );
	float3 greeb = SampleSrgb( g_tGreebMap, g_sWrap, i.vTextureCoords.xy * 8 ).rgb;
	float3 circuit2 = SampleSrgb( g_tCircuitMap, g_sWrap, i.vTextureCoords.xy * float2( 10, 9 ) ).rgb;
	float fresnel = pow( max( -SparkViewVector( normalize( i.vNormalWs ) ).z *
								  ( sin( g_flTime * 6 - 8 * SparkViewVector( normalize( i.vNormalWs ) ).z ) * 0.25 + 0.75 ),
							  0 ),
						 2 );
	float3 noise =
		Tex2DS( g_tNoiseMap, g_sWrap, ( i.vTextureCoords.xy + float2( 0, g_flTime * 1 ) ) * float2( 1, 0.5 ) ).rgb;
	float mask = 0;
	if ( i.vSparkPosition.z > 0.6 )
	{
		mask = 1;
	}
	else
	{
		mask = clamp( abs( i.vSparkPosition.y ) - 0.05 / 0.5, 0, 1 );
	}
	emission = ( ( greeb * noise + circuit2 ) * fresnel ) * tint * mask;
	return float4( emission, opacity );
}
#endif

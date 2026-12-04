// HEADER: Description = "NS2 storm";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"
float g_flOffset < Default1( 0.0 ); >;
float g_flStartTime < Default1( 0.0 ); >;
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
	float phase = (g_flTime - g_flStartTime) * 4.4;
	float height = pow( 1 + sin( phase ), 2 ) * ( 1 + g_flOffset );
	i.vPositionWs.xyz += i.vNormalWs * ( 0.4 * ( height + 1 ) );
	i.vPositionPs = Position3WsToPs( i.vPositionWs.xyz );
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/surface_lighting.hlsl"

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

float g_flIntensity < Default1( 1.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	const float3 tint = float3( 1.0, 0.6, 0.2 ) * g_flIntensity;
	float t_storm = g_flTime - g_flStartTime;
	float height = pow( 1 + sin( t_storm * 4.4 ), 2 ) * ( 1 + g_flOffset );
	float3 noise2 = Tex2DS( g_tNoiseMap, g_sWrap,
							( i.vTextureCoords.xy + float2( t_storm * -0.25, t_storm * -0.25 ) ) * float2( 3.2, 2 ) )
						.rgb;
	const float frequency = 3.14159 * 1.4;
	float amount = max( pow( sin( t_storm * frequency ), 2 ) + 0.6 * pow( sin( t_storm * frequency + 0.28 ), 2 ), 0 );
	emission = (noise2)*tint * amount + float3( -0.4, -0.5, 0.05 ) * g_flIntensity;
	sparkAlbedo = (noise2)*tint * amount;
	opacity = noise2.r * amount;
	clip( opacity - 0.5 );
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

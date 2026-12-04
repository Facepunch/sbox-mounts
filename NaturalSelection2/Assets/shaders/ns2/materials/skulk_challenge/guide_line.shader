// HEADER: Description = "NS2 guide_line";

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
RenderState( CullMode, NONE );

CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_emissiveMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float scrollSpeed = 1.0f;
	float endFade = saturate( -i.vTextureCoords.xy.y );
	endFade = endFade * endFade;
	float distFade = saturate(
		length( ( SparkViewVector( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz - g_vCameraPositionWs ) /
				  NS2_METRE ) ) *
			0.5 -
		0.5 );
	distFade = distFade * distFade;
	const float normalCosFadeStart = 0.25f;
	float normalFade =
		abs( dot( normalize( ( SparkViewVector( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz -
												g_vCameraPositionWs ) /
							   NS2_METRE ) ),
				  SparkViewVector( normalize( i.vNormalWs ) ) ) );
	normalFade = saturate( normalFade / normalCosFadeStart );
	emission = SampleSrgb( g_tEmissiveMap, g_sWrap,
						   float2( i.vTextureCoords.xy.x, i.vTextureCoords.xy.y + g_flTime * scrollSpeed ) )
				   .rgb *
			   distFade * endFade * normalFade;
	return float4( emission, opacity );
}
#endif

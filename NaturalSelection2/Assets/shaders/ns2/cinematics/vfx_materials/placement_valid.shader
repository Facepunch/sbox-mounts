// HEADER: Description = "NS2 placement_valid";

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

CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normalMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNormalMap < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float3 g_vTint < Default3( 0, 0, 0 ); >;
float g_flEdge < Default1( 3 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	float3 tsNormal = Ns2DecodeNormal( Tex2DS( g_tNormalMap, g_sWrap, i.vTextureCoords.xy ) );
	float3 vsNormal = tsNormal.x * SparkViewVector( normalize( i.vTangentUWs ) ) +
					  tsNormal.y * SparkViewVector( normalize( i.vTangentVWs ) ) +
					  tsNormal.z * SparkViewVector( normalize( i.vNormalWs ) );
	vsNormal = normalize( vsNormal );
	float3 vsView = normalize(
		( SparkViewVector( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz - g_vCameraPositionWs ) /
		  NS2_METRE ) );
	float f = 1 - saturate( dot( vsView, -vsNormal ) );
	emission = g_vTint * pow( f, g_flEdge );
	return float4( emission, opacity );
}
#endif

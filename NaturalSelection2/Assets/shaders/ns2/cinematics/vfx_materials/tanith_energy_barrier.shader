// HEADER: Description = "NS2 tanith_energy_barrier";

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
CreateInputTexture2D( CloudMap, Linear, 8, "None", "_cloudMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tCloudMap < Channel( RGBA, Box( CloudMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normalMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNormalMap < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float max_dist = 4.0f;
	const float min_dist = 1.0f;
	float distance =
		( SparkViewVector( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz - g_vCameraPositionWs ) /
		  NS2_METRE )
			.z;
	float hide_opacity = saturate( ( max_dist - distance ) / ( max_dist - min_dist ) );
	hide_opacity = hide_opacity * hide_opacity;
	float4 tex3 = SampleSrgb( g_tCloudMap, g_sWrap, i.vTextureCoords.xy * 2 + float2( g_flTime * 1, g_flTime * 0.5 ) );
	float4 tex2 =
		SampleSrgb( g_tEmissiveMap, g_sWrap, i.vTextureCoords.xy * .3 + float2( g_flTime * -.2, g_flTime * -.5 ) );
	float4 tex =
		SampleSrgb( g_tEmissiveMap, g_sWrap,
					i.vTextureCoords.xy * 1.5 + float2( g_flTime * .5, g_flTime * -0.8 ) +
						( Ns2DecodeNormal( Tex2DS( g_tNormalMap, g_sWrap,
												   i.vTextureCoords.xy * 3 + float2( g_flTime * -1, g_flTime * 2 ) ) )
							  .xy *
						  .1 ) );
	emission = ( tex.r + tex2.r ) * hide_opacity;
	opacity = ( tex.r + tex2.r ) * hide_opacity;
	return float4( emission, opacity );
}
#endif

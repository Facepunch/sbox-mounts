// HEADER: Description = "NS2 pulse_gre_elec";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
#include "sbox/shared.slangh"
float g_flElecAmount < Default1( 1.0 ); >;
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
	i.vPositionWs.xyz += i.vNormalWs * ( 1.6 * pow( sin( g_flTime * 4.7 ), 6 ) * g_flElecAmount );
	i.vPositionPs = Position3WsToPs( i.vPositionWs.xyz );
	return FinalizeVertex( i );
}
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
	const float3 tint = float3( 40, 120, 168 );
	float4 tex3 = SampleSrgb( g_tCloudMap, g_sWrap, i.vTextureCoords.xy + float2( g_flTime * -.1, g_flTime * 0.5 ) );
	float4 tex2 = SampleSrgb( g_tEmissiveMap, g_sWrap, i.vTextureCoords.xy + float2( g_flTime * .2, g_flTime * .16 ) );
	float4 tex =
		SampleSrgb( g_tEmissiveMap, g_sWrap,
					i.vTextureCoords.xy * 2.4 + float2( g_flTime * .25, g_flTime * -1 ) +
						( Ns2DecodeNormal( Tex2DS( g_tNormalMap, g_sWrap,
												   i.vTextureCoords.xy * 2.5 + float2( g_flTime * -0.1, g_flTime * 0.1 ) ) )
							  .xy *
						  .05 ) );
	float height = pow( sin( g_flTime * 4.7 ), 6 );
	emission = tex.rgb * tex2.rgb * ( tint + height * float3( 0, 0, 280 ) ) * ( 1 - 0.9 * height );
	opacity = ( tex.rgb * tex3.a * tex3.rgb * 5 * g_flElecAmount ).r;
	return float4( emission, opacity );
}
#endif

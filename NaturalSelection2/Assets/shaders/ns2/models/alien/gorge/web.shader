// HEADER: Description = "NS2 web";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
#include "sbox/shared.slangh"
struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};
struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#define NS2_VERTEX_COLOR 1
#include "include/surface_vertex.hlsl"
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

CreateInputTexture2D( AlbedoMap, Linear, 8, "None", "_albedoMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tAlbedoMap < Channel( RGBA, Box( AlbedoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flHighlight < Default1( 0.0 ); >;
float g_flTextureIndex < Default1( 0 ); >;
float g_flNumRows < Default1( 1 ); >;
float g_flNumColumns < Default1( 2 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	float highlightId = g_flHighlight;
	float2 uv = i.vTextureCoords.xy;
	float row = floor( g_flTextureIndex / g_flNumColumns );
	float col = g_flTextureIndex - row * g_flNumColumns;
	uv.x = ( col + uv.x ) / g_flNumColumns;
	uv.y = ( row + uv.y ) / g_flNumRows;
	float4 tex = SampleSrgb( g_tAlbedoMap, g_sWrap, uv );
	emission = tex.rgb * i.vColor.rgb;
	return float4( emission, opacity );
}
#endif

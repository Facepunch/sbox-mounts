// HEADER: Description = "NS2 alien_emissive";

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

CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_emissiveMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flHiddenAmount < Default1( 0.0 ); >;
float g_flHighlight < Default1( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	float f = 1 - g_flHiddenAmount;
	float4 tex = SampleSrgb( g_tEmissiveMap, g_sWrap, i.vTextureCoords.xy );
	emission = tex.rgb * i.vColor.rgb;
	opacity = tex.a * i.vColor.a * f;
	return float4( emission, opacity );
}
#endif

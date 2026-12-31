#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/shared.slangh"
#define CUSTOM_MATERIAL_INPUTS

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
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

RenderState( CullMode, NONE );
SamplerState g_sPage < Filter( Point ); AddressU( CLAMP ); AddressV( CLAMP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return g_tColor.Sample( g_sPage, i.vTextureCoords.xy );
}
#endif

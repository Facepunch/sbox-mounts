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
float g_flSlide < Attribute( "DoorSlide" ); Default( 0 ); >;
float g_flLight < Attribute( "PageLight" ); Default( 1 ); >;
SamplerState g_sPage < Filter( Point ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	if ( g_flSlide > 0 )
	{
		// DrawBStoneDoorPanels clips the inner edges and scrolls the two half-pages.
		float halfSlide = g_flSlide * (0.5 - 0.016);
		clip( abs( uv.x - 0.5 ) - halfSlide );
		uv.x += uv.x < 0.5 ? halfSlide : -halfSlide;
	}
	return g_tColor.Sample( g_sPage, uv ) * float4( g_flLight, g_flLight, g_flLight, 1 );
}
#endif

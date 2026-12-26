#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#include "sbox/shared.slangh"
#define CUSTOM_MATERIAL_INPUTS
struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 diffuse : COLOR0 < Semantic( Color ); >;
};
struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 diffuse : COLOR0;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.diffuse = v.diffuse;
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
// PC Expl and Blst material 0x18. Keep the alpha ramp and depth test,
// with no depth writes or back-face culling on the effect planes.
BoolAttribute( translucent, S_TRANSLUCENT );
RenderState( CullMode, NONE );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
float4 g_vSoteExhaust < Attribute( "SoteExhaust" ); Default4( 1, 1, 1, 1 ); >;
// Instance-only crop for the menu Destroyer. Zero leaves the original
// Outrider and every other effect on the unmodified retail alpha ramp.
float g_flPortMask < Attribute( "SotePortMask" ); Default( 0 ); >;
SamplerState g_sWrap < Filter( Bilinear ); AddressU( WRAP ); AddressV( WRAP ); >;
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 pixel = g_tColor.SampleLevel( g_sWrap, i.vTextureCoords.xy, 0 );
	if ( g_flPortMask > 0.5 )
	{
		// Normalize G540's inset UVs to the original plane edges.
		float2 uv = saturate( (i.vTextureCoords.xy - float2(0.0123,0.0142)) / float2(0.9752,0.9509) );
		float2 p = abs( 2.0 * uv - 1.0 );
		if ( g_flPortMask < 1.5 )
		{
			// The three main G390 hexagons have vertical sides and a top point.
			float rim = max( p.x, 0.5 * p.x + p.y );
			pixel.a *= 1.0 - smoothstep( 0.46, 1.0, rim );
		}
		else if ( g_flPortMask < 2.5 )
			pixel.a *= 1.0 - smoothstep( 0.4, 1.0, length( p ) );
		else
		{
			float width = 1.0 - 0.52 * uv.y;
			pixel.a *= (1.0 - smoothstep( 0.0, width, p.x )) * (1.0 - smoothstep( 0.13, 1.0, uv.y ));
		}
	}
	float3 color = SrgbLinearToGamma( pixel.rgb ) * i.diffuse.rgb * g_vSoteExhaust.rgb;
	return float4( SrgbGammaToLinear( color ), pixel.a * i.diffuse.a * g_vSoteExhaust.a );
}
#endif

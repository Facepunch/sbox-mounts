#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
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
RenderState( CullMode, NONE );
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
// PRBT pictures 649 and 650 wrap at 32 pixels. Discard transparent
// white before filtering and retain the dark rim inside the cutout.
float4 texel( int2 p )
{
	float4 c = g_tColor.Load( int3( p & 31, 0 ) );
	return float4( SrgbLinearToGamma( c.rgb ) * c.a, c.a );
}
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy * 32.0 - 0.5;
	int2 p = int2( floor( uv ) );
	float2 wt = frac( uv );
	float4 a = lerp( texel( p ), texel( p + int2( 1, 0 ) ), wt.x );
	float4 b = lerp( texel( p + int2( 0, 1 ) ), texel( p + int2( 1, 1 ) ), wt.x );
	float4 c = lerp( a, b, wt.y );
	clip( c.a - 0.5 );
	return float4( SrgbGammaToLinear( c.rgb * i.diffuse.rgb ), 1 );
}
#endif

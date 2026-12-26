// Sith Engine Lightsaber rdPolyline shader (point-filtered fullbright blade cards + UV-V hum shimmer)

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/common_features.slangh"

Feature( F_TIP_CUTOUT, 0..1, "Tip Alpha Cutout" );
Feature( F_NO_DEPTH_WRITE, 0..1, "No Depth Write" );

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_TIP_CUTOUT, F_TIP_CUTOUT, Sys( ALL ) );
StaticCombo( S_NO_DEPTH_WRITE, F_NO_DEPTH_WRITE, Sys( ALL ) );
#endif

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

#if S_TIP_CUTOUT
	BoolAttribute( alphatest, true );
#endif

#if S_NO_DEPTH_WRITE
	RenderState( DepthWriteEnable, false );
#endif

RenderState( CullMode, NONE );

SamplerState g_sSampler0 < Filter( Point ); AddressU( CLAMP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

float g_flUvScrollV < Attribute( "UvScrollV" ); Default1( 0.0 ); >;
float g_flEmissionBoost < Attribute( "EmissionBoost" ); Default1( 1.45 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = float2( i.vTextureCoords.x, i.vTextureCoords.y + g_flUvScrollV );
	float4 color = g_tColor.Sample( g_sSampler0, uv );

	#if S_TIP_CUTOUT
		clip( color.a - 0.5 );
	#endif

	return float4( color.rgb * g_flEmissionBoost, 1.0 );
}
#endif

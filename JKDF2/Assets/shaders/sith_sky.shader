// Sith Engine sky shader (Doom-style point filtering)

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

SamplerState g_sSampler0 < Filter( Point ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2DArray g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float g_flHorizonPixelsPerRev < Attribute( "HorizonPixelsPerRev" ); Default1( 768.0 ); >;
float2 g_vSkyOffset < Attribute( "SkyOffset" ); Default2( 0.0, 0.0 ); >;
float g_flIsCeilingSky < Attribute( "IsCeilingSky" ); Default1( 0.0 ); >;

#define TAU 6.28318530718

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 worldPos = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 dir = normalize( worldPos - g_vCameraPositionWs.xyz );

	uint w, h, n;
	g_tColor.GetDimensions( w, h, n );
	float wf = max( float( w ), 1.0 );
	float hf = max( float( h ), 1.0 );

	float2 uv;
	if ( g_flIsCeilingSky > 0.5 )
	{
		float denom = abs( dir.z ) > 0.02 ? abs( dir.z ) : 0.02;
		uv = ( dir.xy / denom ) * 0.5 + g_vSkyOffset / float2( wf, hf );
	}
	else
	{
		float azimuth = atan2( dir.y, dir.x );
		float elevation = asin( clamp( dir.z, -1.0, 1.0 ) );
		float repeats = max( g_flHorizonPixelsPerRev / wf, 1.0 );
		uv.x = -azimuth / TAU * repeats + g_vSkyOffset.x / wf;
		uv.y = 0.5 - ( elevation / ( TAU * 0.25 ) ) * 0.5 + g_vSkyOffset.y / hf;
	}

	float3 col = g_tColor.Sample( g_sSampler0, float3( uv, 0 ) ).rgb;
	return float4( col, 1.0 );
}
#endif

// HEADER: Description = "Doom sky";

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

SamplerState g_sSampler0 < Filter( Point ); AddressU( WRAP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2DArray g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

#define TAU 6.28318530718
float3 g_vSkyAlignment < Attribute( "SkyAlignment" ); Default3( 1.0, 0.0, 0.0 ); >;
#define SKY_HORIZON_ROW 100.0
#define SKY_DEG_PER_ROW 0.422

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
    float3 vDir = normalize( i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz - g_vCameraPositionWs.xyz );

    float flAzimuth = atan2( vDir.y, vDir.x );
    float flElevation = degrees( asin( clamp( vDir.z, -1.0, 1.0 ) ) );

    uint w, h, n;
    g_tColor.GetDimensions( w, h, n );

    float u = ( flAzimuth / TAU * 1024.0 + g_vSkyAlignment.y ) * g_vSkyAlignment.x / w;
    float v = ( SKY_HORIZON_ROW + g_vSkyAlignment.z - flElevation / SKY_DEG_PER_ROW ) / h;

    float3 vColor = g_tColor.Sample( g_sSampler0, float3( u, v, 0 ) ).rgb;
    return float4( vColor, 1.0 );
}
#endif

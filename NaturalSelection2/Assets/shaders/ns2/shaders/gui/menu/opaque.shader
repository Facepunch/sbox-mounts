// HEADER: Description = "NS2 opaque";

#include "sbox/pass.slangh"
Mode( Default );
Mode( Forward );
#include "sbox/ui/features.slangh"
#include "sbox/ui/common.slangh"
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/ui/vertex.slangh"
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/gui_pixel.hlsl"
CreateInputTexture2D( BaseTexture, Linear, 8, "None", "_baseTexture", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tBaseTexture < Attribute( "Texture" ); Channel( RGBA, Box( BaseTexture ), Linear ); OutputFormat( DXT5 ); SrgbRead( True ); >;

void MaterialShader( bool textured, float2 texCoord, float4 color, inout float4 resultColor )
{
	resultColor = float4( g_tBaseTexture.Sample( g_sSparkWrap, texCoord ).rgb, 1.0f ) * color;
}

#include "include/gui_output.hlsl"
#endif

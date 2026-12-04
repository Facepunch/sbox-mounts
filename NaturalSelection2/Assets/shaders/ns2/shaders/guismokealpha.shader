// HEADER: Description = "NS2 guismokealpha";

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
Texture2D g_tBaseTexture < Attribute( "Texture" ); Channel( RGBA, Box( BaseTexture ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Noise, Linear, 8, "None", "_noise", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoise < Channel( RGBA, Box( Noise ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flCorrectionX < Default1( 0.5 ); >;
float g_flCorrectionY < Default1( 0.5 ); >;
float g_flTimeOffset < Default1( 1.0 ); >;
float g_flFadeStartTime < Default1( 0.0 ); >;
float g_flFadeEndTime < Default1( 1.0 ); >;
float g_flFadeTarget < Default1( 1.0 ); >;

void MaterialShader( bool textured, float2 texCoord, float4 color, inout float4 resultColor )
{

	float t = 2.5 * ( g_flTime + g_flTimeOffset );
	const float4 tint = float4( 4.1, 2.2, 1.3, 1.1 );
	const float4 tintoffset = float4( .16, .12, .05, 1 );

	const float2 correction = float2( g_flCorrectionX, g_flCorrectionY );

	float2 scrollingTexCoord = texCoord * correction * float2( 0.5, 0.5 );
	scrollingTexCoord.x += ( ( t * 0.003 ) );
	scrollingTexCoord.y += ( t * 0.002 );
	float4 noiseMap = g_tNoise.Sample( g_sSparkWrap, scrollingTexCoord );

	const float2 correction2 = float2( g_flCorrectionX + 0.6, g_flCorrectionY + 0.5 );
	float2 scrollingTexCoord2 = texCoord * correction2 * float2( 0.7, 0.7 );
	scrollingTexCoord2.x += ( ( t * -0.005 ) );
	scrollingTexCoord2.y += ( t * 0.005 );
	float4 noiseMap2 = g_tNoise.Sample( g_sSparkWrap, scrollingTexCoord2 );

	const float2 correction3 = float2( g_flCorrectionX + 0.7, g_flCorrectionY + 0.7 );
	float2 scrollingTexCoord3 = texCoord * correction3 * float2( .6, .8 );
	scrollingTexCoord3.x += ( ( t * 0.01 ) );
	scrollingTexCoord3.y += ( t * 0.01 );
	float4 noiseMap3 = g_tNoise.Sample( g_sSparkWrap, scrollingTexCoord3 );

	float startOpacity = 1.0 - g_flFadeTarget;
	float endOpacity = g_flFadeTarget;
	float fraction = saturate( ( g_flTime - g_flFadeStartTime ) / ( g_flFadeEndTime - g_flFadeStartTime ) );

	float opacityFraction = fraction * fraction;
	float gammaFraction = 2 * fraction - fraction * fraction;

	const float lowGamma = 0.01;
	float startGamma = min( 1.0, startOpacity + lowGamma );
	float endGamma = min( 1.0, endOpacity + lowGamma );

	float gamma = startGamma * ( 1.0 - gammaFraction ) + endGamma * gammaFraction;
	float opacityMult = startOpacity * ( 1.0 - opacityFraction ) + endOpacity * opacityFraction;

	float maskMap = pow( g_tBaseTexture.Sample( g_sSparkWrap, texCoord ).r, 2.2 / gamma );

	float4 result = ( ( noiseMap3 * tintoffset ) + ( noiseMap * noiseMap2 * tint ) );
	result.a *= maskMap * color.a * opacityMult;

	resultColor = result;
}

#include "include/gui_output.hlsl"
#endif

// HEADER: Description = "Unity cubemap sky";

#include "sbox/pass.slangh"
Mode( Forward );

#include "sbox/system.slangh"
#include "sbox/shading.slangh"
#include "sbox/math.slangh"
#include "sbox/sky.slangh"

struct VertexInput
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PixelInput
{
	float3 vDirection : TEXCOORD0;
	float4 vPositionPs : SV_Position;
};

[shader( "vertex" )] PixelInput MainVs( const VertexInput i )
{
	PixelInput o;
	o.vDirection = ComputeSkyLookupInterpolant( i.vPositionOs.xyz, false );
	o.vPositionPs = Position3WsToPs( g_vCameraPositionWs + i.vPositionOs.xyz * (g_flNearPlane + g_flFarPlane) );
	return o;
}

BoolAttribute( sky, true );

CreateInputTexture2D( SkyTexture, Srgb, 8, "", "", "Texture", Default3( 1, 1, 1 ) );
CreateTexture2D( g_tSkyTexture ) < Channel( RGB, Box( SkyTexture ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

bool g_bUseNoise;
CreateInputTexture2D( NoiseTexture, Linear, 8, "", "", "Texture", Default3( 0, 0, 0 ) );
CreateTexture2D( g_tNoiseTexture ) < Channel( RGB, Box( NoiseTexture ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;

bool g_bUseStars;
CreateInputTexture2D( StarsTexture, Srgb, 8, "", "", "Texture", Default3( 0, 0, 0 ) );
CreateTexture2D( g_tStarsTexture ) < Channel( RGB, Box( StarsTexture ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

float3 g_vTint < Attribute( "SkyTint" ); Default3( 1, 1, 1 ); >;
float3 g_vExposure < Default3( 1, 1, 1 ); >;

float3 g_vSkyColor < Default3( 0.0, 0.35, 1.0 ); >;
float3 g_vHorizonColor < Default3( 0.0, 0.7, 0.8 ); >;
float g_flGlowIntensity < Default( 0.04 ); >;

float g_flAuroraDistort < Default( 1.0 ); >;
float g_flAuroraIntensity < Default( 1.0 ); >;
float g_flNoiseFrequency < Default ( 1.0 ); >;
float g_flNoiseGradientMultiplier < Default ( 1.0 ); >;

float2 g_vStarsScale < Default2( 1.0, 1.0 ); >;
float g_flStarsIntensity < Default( 1.0 ); >;
float g_flStarsMaskMinValue < Default( 0 ); >;

float g_flAnimationSpeed < Default( 0 ); >;

float2 g_vSkyScale < Default2( 1, 1 ); >;

bool g_bGrayscaleSky < Default( 0 ); >;

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 direction = normalize( i.vDirection );
	direction = float3( -direction.y, direction.z, direction.x );
	float2 uv;
	uv.x = atan2( direction.x, direction.z ) / ( 2.0 * 3.14159265 ) + 0.5;
	uv.y = acos( clamp( direction.y, -1.0, 1.0 ) ) / 3.14159265;


	float3 outputColor = Tex2DLevel( g_tSkyTexture, uv * g_vSkyScale, 0 ).rgb;
	if ( g_bGrayscaleSky )
	{
		float3 base = lerp( g_vHorizonColor, g_vSkyColor, saturate( direction.y ) );
		float brightness = pow( outputColor.r, 1.0 / 2.2 );
		if ( brightness < 0.5 )
			outputColor = 2 * base * brightness;
		else
			outputColor = 1 - 2 * ( 1 - base ) * ( 1 - brightness );
		outputColor = lerp( base, outputColor, g_flGlowIntensity );
	}

	if ( g_bUseStars )
	{
		float3 stars = Tex2DLevel( g_tStarsTexture, uv * g_vStarsScale, 0 ).rgb;
		float mask = step( g_flStarsMaskMinValue, stars.r );
		outputColor += ( stars * mask * g_flStarsIntensity );
	}

	if ( g_bUseNoise )
	{
		float2 uvNoise = float2( uv.x * g_flNoiseFrequency + (g_flTime * g_flAnimationSpeed * .05), uv.y * g_flNoiseFrequency );
		float4 noise = Tex2DLevel( g_tNoiseTexture, uvNoise, 0 );
		float2 noise2 = ( ( noise.rg * 2 ) - 1 ) * g_flAuroraDistort * 0.05;
		float3 finalNoise = Tex2DLevel( g_tNoiseTexture, uvNoise + noise2, 0 ).rgb * g_flAuroraIntensity * g_flNoiseGradientMultiplier;
		outputColor += finalNoise;
	}

	return float4( outputColor * g_vExposure * g_vTint, 1 );
}

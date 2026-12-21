// HEADER: Description = "Unity's vignette, colour grading and tonemapping, as the high definition pipeline's uber pass and lookup builder do them";

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float2 vTexCoord : TEXCOORD0;

	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xy, 0.0f, 1.0f );
	o.vTexCoord = i.vTexCoord;
	return o;
}

#include "sbox/post/common.slangh"

Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;

// The grading as a lookup: 32 slices of blue side by side, each red across and green down, over Unity's LogC encoding
CreateTexture2D( g_tGrading ) < SrgbRead( false ); Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
bool g_bGraded < Default( 0 ); >;
// 0 none, 1 neutral
int g_nTonemap < Default( 1 ); >;
// The vignette as the pipeline hands it over: intensity, smoothness, roundness, and 1 where it's round on screen. Zero intensity is none.
float4 g_vVignette < Default4( 0, 0, 1, 0 ); >;
float2 g_vVignetteCenter < Default2( 0.5, 0.5 ); >;
float4 g_vVignetteColor < Default4( 0, 0, 0, 1 ); >;

static const float GradingSize = 32;

// ALEXA LogC (EI 1000), which Unity's grading lookups span
float3 LinearToLogC( float3 x )
{
	float3 logC = 0.244161 * log10( 5.555556 * x + 0.047996 ) + 0.386036;
	return lerp( 5.301883 * x + 0.092819, logC, step( 0.011361, x ) );
}

float3 Grade( float3 linearColor )
{
	float3 lut = saturate( LinearToLogC( linearColor ) ) * ( GradingSize - 1 );
	float slice = floor( lut.b );
	float next = min( slice + 1, GradingSize - 1 );
	float2 texel = 1 / float2( GradingSize * GradingSize, GradingSize );
	float2 uv = ( lut.rg + 0.5 ) * texel;
	float3 a = Tex2DLevel( g_tGrading, uv + float2( slice * GradingSize * texel.x, 0 ), 0 ).rgb;
	float3 b = Tex2DLevel( g_tGrading, uv + float2( next * GradingSize * texel.x, 0 ), 0 ).rgb;
	return lerp( a, b, lut.b - slice );
}

// The uber pass's procedural vignette, which darkens the exposed colour before it's graded
float3 Vignette( float3 color, float2 uv )
{
	float2 d = abs( uv - g_vVignetteCenter ) * g_vVignette.x;
	d.x *= lerp( 1.0, g_vRenderTargetSize.x / g_vRenderTargetSize.y, g_vVignette.w );
	d = pow( saturate( d ), g_vVignette.z );
	float factor = pow( saturate( 1.0 - dot( d, d ) ), g_vVignette.y );
	return color * lerp( g_vVignetteColor.rgb, 1.0, factor );
}

// Unity's neutral curve (Core's Color.hlsl NeutralTonemap): Hable's shape with its own constants, white at 5.3
float3 NeutralCurve( float3 x, float a, float b, float c, float d, float e, float f )
{
	return ( ( x * ( a * x + c * b ) + d * e ) / ( x * ( a * x + b ) + d * f ) ) - e / f;
}

float3 NeutralTonemap( float3 x )
{
	const float a = 0.2, b = 0.29, c = 0.24, d = 0.272, e = 0.02, f = 0.3;
	const float whiteLevel = 5.3, whiteClip = 1.0;
	float3 whiteScale = 1.0 / NeutralCurve( whiteLevel, a, b, c, d, e, f );
	x = NeutralCurve( x * whiteScale, a, b, c, d, e, f );
	x *= whiteScale;
	return x / whiteClip;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = CalculateViewportUv( i.vPositionSs.xy );
	float4 color = g_tColorBuffer.SampleLevel( g_sPointWrap, uv, 0 );
	float3 rgb = max( color.rgb, 0 ) * g_flToneMapScalarLinear;
	if ( g_vVignette.x > 0 ) rgb = Vignette( rgb, uv );
	if ( g_bGraded ) rgb = Grade( rgb );
	if ( g_nTonemap == 1 ) rgb = NeutralTonemap( rgb );
	return float4( rgb, color.a );
}

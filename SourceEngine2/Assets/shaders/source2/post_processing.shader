// HEADER: Description = "Source 2 filmic tone curve and color correction";

#include "sbox/pass.slangh"
Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"
#include "sbox/post/common.slangh"
#include "sbox/math.slangh"

struct VertexInput
{
	float3 Position : POSITION < Semantic( PosXyz ); >;
	float2 Uv : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float4 Position : SV_Position;
	float2 Uv : TEXCOORD0;
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.Position = float4( i.Position.xy, 0, 1 );
	o.Uv = i.Uv;
	return o;
}

Texture2D ColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;
Texture3D g_tGradingVolume < SrgbRead( false ); >;
float2 GradingUvTransform;
float4 Curve;
float4 Range;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 source = ColorBuffer.SampleLevel( g_sBilinearClamp, i.Uv, 0 );
	float3 x = clamp( source.rgb * (g_flToneMapScalarLinear * Range.w), 0, Range.y );
	// With zero toe strength the common factor cancels, including at black.
	float3 factor = Range.x == 0.0f ? 1.0f : x;
	float3 output = factor * (x * Curve.x + Curve.y) / (factor * (x * Curve.z + Curve.w) + Range.x);
	float3 color = output * Range.z;
	if ( GradingUvTransform.y > 0 )
	{
		float3 uvw = SrgbLinearToGamma( saturate( color ) ) * GradingUvTransform.x + GradingUvTransform.y;
		color = SrgbGammaToLinear( g_tGradingVolume.SampleLevel( g_sBilinearClamp, uvw, 0 ).rgb );
	}
	return float4( color, source.a );
}

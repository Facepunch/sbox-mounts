#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
#include "sbox/shared.slangh"
#include "sbox/system.slangh"

struct StarInput
{
	float3 direction : POSITION < Semantic( PosXyz ); >;
	float4 data : COLOR0 < Semantic( Color ); >;
	float2 corner : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};
struct StarPixel
{
	float4 position : SV_Position;
	float light : TEXCOORD0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
float4 g_vStarSeed < Attribute( "SoteStarSeed" ); Default4( 0, 0, 0, 0 ); >;

// Skip directly to this point's 4968B0 sample. Invisible points also consume a roll.
uint StarRoll( uint ordinal )
{
	uint state = uint(g_vStarSeed.x) | (uint(g_vStarSeed.y) << 16);
	uint a = 0x41c64e6du;
	uint b = 12345u;
	[unroll] for ( int bit = 0; bit < 11; ++bit )
	{
		if ( (ordinal & 1u) != 0u ) state = a * state + b;
		b *= a + 1u;
		a *= a;
		ordinal >>= 1;
	}
	return state;
}

[shader( "vertex" )] StarPixel MainVs( StarInput v )
{
	StarPixel o;
	float3 delta = v.direction * 12.0;
	float4 clip = Position3WsToPs( g_vCameraPositionWs.xyz + delta );
	float w = max(clip.w, 0.001);
	// One PC point in the 480-line raster, extended horizontally for widescreen.
	float2 raster = float2(480.0 * g_vViewportSize.x / g_vViewportSize.y, 480.0);
	float2 xy = (clip.xy / w * float2(0.5,-0.5) + 0.5) * raster;
	float2 f = frac(xy);
	float2 adjusted = xy - (1.0 - step(0.25, f));
	uint3 data = uint3(round(v.data.rgb * 255.0));
	int sampleValue = int(StarRoll(data.y + 256u * data.z));
	uint gray = abs(float(sampleValue)) * (1.0 / 2147483648.0) > 0.97 ? 255u : data.x;
	if ( any(f < 0.25) || any(f > 0.75) ) gray = (gray >> 1) & 0x7bu;
	o.light = float(gray) / 255.0;
	float2 ndc = ((floor(adjusted) + v.corner) / raster - 0.5) * float2(2,-2);
	float4 farPoint = Position3WsToPs( g_vCameraPositionWs.xyz + delta * (0.999 * g_flFarPlane / w) );
	o.position = float4(ndc, farPoint.z / max(farPoint.w,0.001), 1.0);
	if ( clip.w <= g_vStarSeed.z || any(adjusted < 0.0) || any(adjusted > raster - 2.0) )
		o.position = float4(2,2,0,1);
	return o;
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
[shader( "pixel" )] float4 MainPs( StarPixel i ) : SV_Target0
{
	return float4( SrgbGammaToLinear( i.light.xxx ), 1.0 );
}
#endif

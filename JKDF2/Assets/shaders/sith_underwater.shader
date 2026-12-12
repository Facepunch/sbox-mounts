// Sith Engine underwater view: JKDF2 sector TINT palette effect plus the underwater aspect wobble.
// HEADER: Description = "JKDF2 underwater sector tint and aspect wobble";

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PixelInput
{
	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xy, 0, 1 );
	return o;
}

#include "sbox/post/common.slangh"

Texture2D ColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;
float3 SithTintScale < Attribute( "SithTintScale" ); Default3( 1.0, 1.0, 1.0 ); >;
float SithAspectWobble < Attribute( "SithAspectWobble" ); Default( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = CalculateViewportUv( i.vPositionSs.xy );

	// sithRender.c: aspect = baseAspect + sin( t * 100 deg ) / 60 while the camera sector is underwater.
	uv.x = 0.5 + ( uv.x - 0.5 ) / ( 1.0 + SithAspectWobble );

	float4 scene = ColorBuffer.SampleLevel( g_sBilinearClamp, saturate( uv ), 0 );
	return float4( scene.rgb * SithTintScale, scene.a );
}

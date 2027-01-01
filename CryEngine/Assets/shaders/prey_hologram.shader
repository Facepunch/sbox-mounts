// What Prey's station looks like before it's there: lines of light that run along it, brighter at every edge.
// HEADER: Description = "Prey hologram";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	// A little nearer than what it stands for, which comes to be in the same place
	float3 at = o.vPositionWs;
	at += ( g_vCameraPositionWs - at ) * 0.0006;
	o.vPositionWs = at;
	o.vPositionPs = Position3WsToPs( at );
	return FinalizeVertex( o );
}

#define CUSTOM_MATERIAL_INPUTS 1
#include "sbox/pixel.slangh"

RenderState( DepthWriteEnable, true );
RenderState( CullMode, NONE );

float3 g_vShine < Attribute( "Shine" ); Default3( 0.16, 0.72, 1.0 ); >;
float g_flGone < Attribute( "Gone" ); Default( -1000000.0 ); >;		// it isn't there any more below this height
float g_flFine < Attribute( "Fine" ); Default( 1.0 ); >;			// how small it is, for one that stands on a table

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 here = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
	clip( here.z - g_flGone );

	float3 toEye = g_vCameraPositionWs - here;
	float away = max( length( toEye ), 1 );
	float3 flat = normalize( cross( ddx( here ), ddy( here ) ) );
	float facing = abs( dot( normalize( i.vNormalWs.xyz ), toEye / away ) );
	float edge = pow( saturate( 1 - facing ), 2.2 );

	// Every third line of the picture is left out, or two of them where it's looked at head on. What's behind shows through there
	float row = frac( ( i.vPositionSs.y + 0.5 ) / 3 ) * 3;
	clip( row - ( edge < 0.35 ? 2 : 1 ) );

	// Lines at even heights, as far apart as can be made out from here
	float step = exp2( floor( log2( away * 0.012 * g_flFine + 0.5 ) ) + 1 );
	float height = here.z / step, soft = max( fwidth( height ), 0.02 );
	float line = 1 - smoothstep( 0, soft * 1.5, abs( frac( height ) - 0.5 ) - 0.03 );
	// And a brighter one that runs up it
	float run = frac( here.z / ( step * 40 ) - g_flTime * 0.17 );
	float beam = pow( run, 24 );
	float rim = 1 - saturate( ( here.z - g_flGone ) / ( step * 1.5 ) );

	float up = saturate( flat.z * 0.5 + 0.5 );
	float light = 0.10 + 0.10 * up + edge * 0.85 + line * 0.30 + beam * 0.7 + rim * 5;
	light *= 0.94 + 0.06 * sin( g_flTime * 31 + here.z * 0.01 );
	return float4( g_vShine * light + rim, 1 );
}

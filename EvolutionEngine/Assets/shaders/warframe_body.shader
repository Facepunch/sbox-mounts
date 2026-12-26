// HEADER: Description = "Warframe effect on a body";

// A glow or a layer over a whole character, such as fire, frost or poison. It is drawn a little outside of the character's own
// model. The pictures come from three sides, in the pose that the model was made in, so they work for any model and stay on it.

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Mode( Forward );

#define S_TRANSLUCENT 1

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float3 vPose : TEXCOORD8;
	float3 vPoseNormal : TEXCOORD9;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

// How far outside of the model it is, in inches.
float g_flOffset < Default( 0.15 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	float3 pose = v.vPositionOs.xyz;
	PixelInput o = ProcessVertex( v );
	o.vPose = pose / 39.37008;
	// The normal in the input is packed, and only has to say which side is best here.
	o.vPoseNormal = normalize( pose - float3( 0, 0, pose.z ) + 0.0001 );
	o.vPositionWs += normalize( o.vNormalWs ) * g_flOffset;
	o.vPositionPs = Position3WsToPs( o.vPositionWs );
	return FinalizeVertex( o );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#define BLEND_MODE_ALREADY_SET
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( SrcBlendAlpha, ONE );
RenderState( DstBlendAlpha, INV_SRC_ALPHA );
#include "sbox/pixel.slangh"

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tFirst < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tSecond < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

// How often each repeats per metre in xy and zw, and how far it moves per second.
float4 g_vScale < Default4( 1, 1, 1, 1 ); >;
float4 g_vPan < Default4( 0, 0, 0, 0 ); >;
float g_flUseSecond < Default( 0 ); >;
// Makes thin lines of a soft picture.
float g_flContrast < Default( 1 ); >;
// The colours of dark, middle and bright parts.
float3 g_vLowColor < Default3( 0, 0, 0 ); >;
float3 g_vTint < Default3( 0.5, 0.5, 0.5 ); >;
float3 g_vHighColor < Default3( 1, 1, 1 ); >;
float g_flBrightness < Default( 1 ); >;
// How much of the character it hides where the picture is bright: 0 = only adds light
float g_flCover < Default( 0 ); >;
// How it changes towards the silhouette: 0 = not, 1 = fades there, 2 = is only there
float g_flFresnel < Default( 0 ); >;
float g_flFresnelPower < Default( 1 ); >;
float g_flFade < Default( 1 ); >;

float Read( Texture2D source, float3 pose, float3 weight, float2 scale, float2 pan )
{
	float2 move = frac( pan * g_flTime );
	float side = dot( source.Sample( g_sWrap, pose.yz * scale + move ).rgb, 0.3333 );
	float front = dot( source.Sample( g_sWrap, pose.xz * scale + move ).rgb, 0.3333 );
	return side * weight.x + front * weight.y;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 position = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 weight = abs( i.vPoseNormal );
	weight /= weight.x + weight.y + 0.0001;

	float value = Read( g_tFirst, i.vPose, weight, g_vScale.xy, g_vPan.xy );
	if ( g_flUseSecond > 0.5 ) value += Read( g_tSecond, i.vPose, weight, g_vScale.zw, g_vPan.zw );
	value = pow( saturate( value ), g_flContrast );

	float mask = g_flFade * i.vVertexColor.a;
	if ( g_flFresnel > 0.5 )
	{
		float facing = saturate( abs( dot( normalize( i.vNormalWs ), normalize( g_vCameraPositionWs - position ) ) ) );
		mask *= g_flFresnel > 1.5 ? pow( 1 - facing, max( g_flFresnelPower, 0.01 ) ) : pow( facing, max( g_flFresnelPower, 0.01 ) );
	}

	float3 color = value < 0.5 ? lerp( g_vLowColor, g_vTint, value * 2 ) : lerp( g_vTint, g_vHighColor, value * 2 - 1 );
	float3 light = color * g_flBrightness * mask;
	float alpha = saturate( value * 2 ) * mask * g_flCover;
	light *= Fog::Transmittance( position, i.vPositionSs.xy, 1 );
	light += Fog::Apply( position, i.vPositionSs.xy, 0, 1 ) * alpha;
	return float4( light, alpha );
}
#endif

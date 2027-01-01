// What Prey's Apex is made of: black strands that run along it, swell, part and close again, and gold that shines on them.
// HEADER: Description = "Prey Apex";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
// The engine goes by this when it sorts what's see-through from what's solid. All that is here is light
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vFlow : COLOR0 < Semantic( Color ); >;	// how far it's carried, how many metres one of its units is, how far it ripples, what sets it apart
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 Where : TEXCOORD8;	// both sets of coordinates
};

#include "sbox/vertex.slangh"
#include "sbox/math.slangh"

// How far it's carried from where it is, in metres. That goes by the place alone, so what's joined stays joined, and its gold stays on it
float3 Carried( float3 at, float t )
{
	float3 q = at * 0.0125;
	float3 slow = float3(
		sin( q.y + t * 0.37 ) + 0.5 * sin( q.z * 1.9 - t * 0.51 ),
		sin( q.z * 1.1 + t * 0.33 + 2 ) + 0.5 * sin( q.x * 1.7 + t * 0.47 ),
		sin( q.x * 0.9 + t * 0.41 + 4 ) + 0.5 * sin( q.y * 2.1 - t * 0.39 ) );
	q = at * 0.041;
	float3 quick = float3( sin( q.y + q.z * 0.6 + t * 0.93 ), sin( q.z + q.x * 0.7 - t * 0.81 + 1 ), sin( q.x + q.y * 0.5 + t * 1.03 + 3 ) );
	return slow * 0.8 + quick * 0.35;
}

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	float3 at = i.vPositionOs * i.vFlow.y;
	float t = g_flTime;
	float3 away = Carried( at, t ) * i.vFlow.x;
	// The game has its waves go in and out
	float3 out_ = i.vNormalOs.xyz;
	float wave = sin( dot( at, float3( 0.061, 0.047, 0.053 ) ) - t * 0.9 ) + 0.6 * sin( dot( at, float3( -0.083, 0.097, 0.071 ) ) + t * 1.3 );
	away += out_ * wave * i.vFlow.z;
	i.vPositionOs += away / max( i.vFlow.y, 0.0001 );
	PixelInput o = ProcessVertex( i );
	o.Where = float4( i.vTexCoord.xy, i.vTexCoord2.xy );
	return FinalizeVertex( o );
}

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#define CUSTOM_MATERIAL_INPUTS 1
#include "sbox/pixel.slangh"

Texture2D g_tStrands < SrgbRead( true ); >;	// what they look like, and how much there is of them: half is where they end
Texture2D g_tShade < SrgbRead( true ); >;	// what falls on them, by the second set of coordinates
Texture2D g_tWeb < SrgbRead( true ); >;		// how much gold there is on them in the last channel
Texture2D g_tFire < SrgbRead( true ); >;	// the light that goes over the gold
float2 g_vCrawls < Default2( 0.0, 0.008 ); >;
float2 g_vFireGoes < Default2( 0.0, 0.0 ); >;
float2 g_vShadeGoes < Default2( 0.0, 0.0 ); >;
float g_flHoles < Default( 1.0 ); >;		// whether there are any between them
float g_flFlows < Default( 1.0 ); >;		// how far they're carried about in their picture
float g_flGold < Default( 0.0 ); >;			// how bright the gold on them is
float g_flBright < Default( 1.0 ); >;

#if ( S_TRANSLUCENT )
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, ONE );
RenderState( BlendOp, ADD );
RenderState( DepthWriteEnable, false );
#else
RenderState( DepthWriteEnable, true );
RenderState( AlphaToCoverageEnable, true );
#endif
RenderState( CullMode, NONE );

static const float Turn = 6.2831853;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.Where.xy;
	float t = g_flTime;

#if ( S_TRANSLUCENT )
	// Its own gold only shines, and the light on it goes by the second set
	float4 shape = g_tStrands.Sample( g_sAniso, uv );
	float3 shine = g_tFire.Sample( g_sAniso, i.Where.zw + g_vFireGoes * t ).rgb;
	return float4( shine * shape.a * g_flBright, 0 );
#else
	// They run along it, and are carried to its sides and back as they do. The game's own speed is hard to see
	float2 goes = g_vCrawls * t * 3;
	float2 aside = float2(
		0.026 * sin( Turn * ( uv.y - t * 0.045 ) + 1.3 * sin( Turn * uv.x ) ) + 0.013 * sin( Turn * ( uv.y * 2.3 - t * 0.085 ) + uv.x * 9 ) + 0.006 * sin( Turn * ( uv.y * 5.1 - t * 0.15 ) + uv.x * 21 ),
		0.022 * sin( Turn * ( uv.y * 1.4 + uv.x * 0.8 - t * 0.06 ) ) + 0.010 * sin( Turn * ( uv.y * 3.1 - uv.x * 2 - t * 0.11 ) ) ) * g_flFlows;
	float2 one = uv + aside + goes;
	float4 strands = g_tStrands.Sample( g_sAniso, one );
	float gold = g_flGold > 0 ? g_tWeb.Sample( g_sAniso, one ).a : 0;

	[branch] if ( g_flHoles > 0.5 )
	{
		// Here and there they part, and others close over that
		float2 dx = ddx( uv ), dy = ddy( uv );
		float2 other = float2( 0.37 - uv.x - aside.x * 1.2, uv.y * 0.93 + 0.21 + aside.y ) + goes * float2( 1, 1.5 );
		float part = 0.5 + 0.5 * sin( Turn * ( uv.x * 0.5 + uv.y * 0.35 - t * 0.03 ) + 1.5 * sin( Turn * ( uv.y * 0.6 + t * 0.02 ) + 2 ) );
		part = smoothstep( 0.3, 0.7, part ) * saturate( g_flFlows );
		float2 flipX = dx * float2( -1, 0.93 ), flipY = dy * float2( -1, 0.93 );
		strands = lerp( strands, g_tStrands.SampleGrad( g_sAniso, other, flipX, flipY ), part );
		if ( g_flGold > 0 )
			gold = lerp( gold, g_tWeb.SampleGrad( g_sAniso, other, flipX, flipY ).a, part );
		// They'd be thin where one goes over into the other, and there's always more of it on its way somewhere. It hardly ever tears, though: it's thick
		float swells = 0.48 * part * ( 1 - part ) + ( 0.12 + 0.17 * sin( Turn * ( uv.y * 2.1 - t * 0.16 ) + uv.x * 7 + 2 * sin( Turn * ( uv.y * 0.8 - t * 0.05 ) ) ) ) * saturate( g_flFlows );
		strands.a += swells * smoothstep( 0, 0.25, strands.a );
	}

	float there = 1;
	if ( g_flHoles > 0.5 )
	{
		float off = strands.a - 0.5;
		if ( g_nMSAASampleCount == 1 )
			clip( off );
		there = saturate( off / max( fwidth( strands.a ), 0.0001 ) + 0.5 );
		clip( there - 0.01 );
	}

	// What's wet on them glints as it goes by
	float glints = 0.5 + 0.5 * sin( Turn * ( uv.y * 1.7 - t * 0.21 ) + uv.x * 11 + 2.2 * sin( Turn * ( uv.y * 0.9 + uv.x - t * 0.07 ) ) );
	float3 shade = g_tShade.Sample( g_sAniso, i.Where.zw + g_vShadeGoes * t ).rgb;
	float3 light = strands.rgb * shade * g_flBright * lerp( 1, 0.7 + 0.95 * glints * glints * glints, saturate( g_flFlows ) );
	if ( g_flGold > 0 )
		light += g_tFire.Sample( g_sAniso, uv + g_vFireGoes * t ).rgb * gold * g_flGold;
	return float4( light, there );
#endif
}

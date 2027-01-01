// What Prey's coral looks like: threads, veils and wisps of golden light that sway, billow and drift.
// HEADER: Description = "Prey coral";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
// The engine goes by this when it sorts what's see-through from what's solid
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
#include "sbox/shared.slangh"

#define STRAND 0
#define VEIL 1
#define WISP 2
#define MOTE 3

struct VertexInput
{
	// Strands: the middle, which way it goes, how far along and which side, how thick and which row of the pattern.
	// Veils: where it is, which way it faces, how far along and across, half how wide and which row.
	// Wisps and motes: the middle, nothing, which corner, how large and what sets it apart
	#include "sbox/common_vertex_input.slangh"
	float4 vData : COLOR0 < Semantic( Color ); >;	// which of them, how freely it sways, how far a mote drifts, how much there is of it
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 Where : TEXCOORD8;	// along or across, across or down, which row, how much there is of it
	nointerpolation float Kind : TEXCOORD9;
};

#include "sbox/vertex.slangh"
#include "sbox/math.slangh"

// How far it's carried from where it hangs. That goes by the place alone, so what's joined stays joined
float3 Sway( float3 at )
{
	float t = g_flTime;
	float3 q = at * 0.0105;
	float3 slow = float3(
		sin( q.y + t * 0.31 ) + 0.5 * sin( q.z * 1.9 - t * 0.43 ),
		sin( q.z * 1.1 + t * 0.27 + 2 ) + 0.5 * sin( q.x * 1.7 + t * 0.39 ),
		sin( q.x * 0.9 + t * 0.35 + 4 ) + 0.5 * sin( q.y * 2.1 - t * 0.33 ) );
	q = at * 0.047;
	float3 quick = float3( sin( q.y + q.z * 0.6 + t * 0.9 ), sin( q.z + q.x * 0.7 - t * 0.8 + 1 ), sin( q.x + q.y * 0.5 + t + 3 ) );
	return slow * 6.5 + quick * 1.7;
}

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	int kind = (int)( i.vData.x + 0.5 );
	float3 at = o.vPositionWs, way = o.vNormalWs;
	float2 place = i.vTexCoord.xy;
	float size = i.vTexCoord2.x, row = i.vTexCoord2.y, t = g_flTime;

	at += Sway( at ) * i.vData.y;
	if ( kind == MOTE )
	{
		float own = row * 6.283;
		at += float3( sin( t * 0.23 + own * 3 ), sin( t * 0.19 + own * 7 ), sin( t * 0.27 + own * 5 ) + 0.4 * sin( t * 0.6 + own ) ) * i.vData.z;
	}

	float3 toEye = g_vCameraPositionWs - at;
	float away = max( length( toEye ), 0.01 );
	// What's thinner than a pixel is a pixel wide, and as much fainter
	float pixel = away * 2 / max( abs( g_matViewToProjection[1][1] ) * g_vViewportSize.y, 1 );
	float there = 1;

	if ( kind == STRAND )
	{
		float soft = size * 3.8 * ( 1 + 0.22 * sin( place.x * 1.3 - t * 0.8 + row * 9 ) );
		float wide = max( soft, size > 0 ? pixel * 1.3 : 0 );
		there = wide > 0 ? soft / wide : 0;
		float3 side = cross( way, toEye / away );
		at += side / max( length( side ), 0.05 ) * wide * place.y;
	}
	else if ( kind == VEIL )
	{
		float edge = abs( place.y * 2 - 1 );
		at += way * size * ( 0.12 + 0.4 * edge ) * ( sin( place.x * 4.1 - t * 0.7 + place.y * 2.6 + row * 9 ) + 0.4 * sin( place.x * 9.3 + t * 1.1 - place.y * 4 ) );
	}
	else
	{
		float wide = max( size, pixel * 1.5 );
		there = saturate( size * size / ( wide * wide ) );
		float3 right = normalize( cross( toEye, abs( toEye.z ) > away * 0.98 ? float3( 1, 0, 0 ) : float3( 0, 0, 1 ) ) );
		float3 up = normalize( cross( right, toEye ) );
		at += ( right * place.x + up * place.y ) * wide;
	}
	// It would fill the view of whoever stands in it
	there *= smoothstep( 4, 60, away ) * i.vData.w;

	o.vPositionWs = at;
	o.vPositionPs = Position3WsToPs( at );
	o.Where = float4( place, row, there );
	o.Kind = kind;
	return FinalizeVertex( o );
}

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#define CUSTOM_MATERIAL_INPUTS 1
#include "sbox/pixel.slangh"

Texture2D g_tStrands < SrgbRead( false ); >;
Texture2D g_tGlow < SrgbRead( true ); >;
Texture2D g_tVeins < SrgbRead( true ); >;
float g_flShine < Default( 1.0 ); Range( 0.0, 10.0 ); >;
float g_flCover < Default( 1.0 ); Range( 0.0, 4.0 ); >;

RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( BlendOp, ADD );
RenderState( SrcBlendAlpha, ONE );
RenderState( DstBlendAlpha, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

static const float3 Pale = float3( 1.0, 0.78, 0.4 );

// The game's own colours, but nearer to pale gold than to fire
float3 Mild( float3 color )
{
	return lerp( color, dot( color, float3( 0.35, 0.5, 0.15 ) ) * float3( 1.2, 0.8, 0.34 ), 0.5 );
}

// Between 0 and 1, coming and going along it
float Drift( float x, float which )
{
	return 0.5 + 0.28 * sin( x + which ) + 0.22 * sin( x * 1.73 + which * 2.1 );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	int kind = (int)( i.Kind + 0.5 );
	float t = g_flTime, u = i.Where.x, v = i.Where.y, row = i.Where.z, there = i.Where.w;
	float3 here = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 light;
	float cover, soft = 6;

	if ( kind == STRAND )
	{
		float own = row * 41;
		float body = saturate( exp( -v * v * 4.6 ) - 0.01 );
		// Fine threads that wind about each other inside of it
		float broad = fwidth( v ) * 0.8, threads = 0;
		for ( int k = 0; k < 3; k++ )
		{
			float middle = ( 0.2 + 0.4 * Drift( u * 1.7 - t * 0.12, own + k * 5 ) ) * sin( u * ( 4.7 + k * 1.9 ) + own * ( k + 1 ) + t * ( 0.22 + 0.09 * k ) );
			float w = 0.06 + broad, off = ( v - middle ) / w;
			threads += exp( -off * off ) * 0.06 / w;
		}
		float3 flow = g_tVeins.Sample( g_sTrilinearWrap, float2( u * 0.4 - t * 0.035, row + v * 0.1 ) ).rgb;
		flow = Mild( flow );
		float pulse = pow( 0.5 + 0.5 * sin( u * 1.9 - t * 1.25 + own ), 9 );
		float seen = lerp( 0.22, 1, smoothstep( 0.2, 0.75, Drift( u * 1.1 - t * 0.16, own ) ) );
		light = flow * ( body * 0.34 + threads * 0.62 ) * seen + Pale * pulse * ( body * 0.12 + threads * 0.4 );
		cover = dot( light, float3( 0.45, 0.55, 0.1 ) );
	}
	else if ( kind == VEIL )
	{
		float edge = smoothstep( 0, 0.34, min( v, 1 - v ) );
		float bend = 0.05 * sin( u * 6.5 + t * 0.55 + row * 9 ) + 0.03 * sin( u * 13 - t * 0.4 );
		float a = g_tStrands.Sample( g_sTrilinearWrap, float2( u - t * 0.018, saturate( v + bend ) ) ).a;
		float b = g_tStrands.Sample( g_sTrilinearWrap, float2( u * 0.63 + t * 0.012 + 0.4, saturate( 1 - v + bend ) ) ).a;
		float3 flow = g_tGlow.Sample( g_sTrilinearWrap, float2( u * 0.4 - t * 0.025, v + bend * 2 + t * 0.01 ) ).rgb;
		flow = Mild( flow );
		float3 toEye = normalize( g_vCameraPositionWs - here );
		float facing = abs( dot( normalize( i.vNormalWs.xyz ), toEye ) ), flat = abs( dot( normalize( cross( ddx( here ), ddy( here ) ) ), toEye ) );
		// It thins out before it's seen from the side, where it would end in a line. What shows are folds that wander across it
		float fold = 0.5 + 0.5 * sin( v * 15 + sin( u * 3.1 - t * 0.5 + row * 9 ) * 2.6 + t * 0.35 );
		float film = 0.04 + 0.2 * fold * fold;
		float seen = edge * smoothstep( 0.05, 0.6, facing ) * smoothstep( 0.02, 0.3, flat ) * lerp( 0.3, 1, smoothstep( 0.2, 0.8, Drift( u * 1.4 - t * 0.13, row * 23 ) ) );
		light = ( flow * ( a * 0.26 + b * 0.18 ) + ( flow * 0.7 + float3( 1, 0.72, 0.36 ) * 0.2 ) * film ) * seen;
		cover = dot( light, float3( 0.45, 0.55, 0.1 ) );
		soft = 14;
	}
	else
	{
		float r2 = u * u + v * v, rim = saturate( 1 - r2 );
		if ( kind == MOTE )
		{
			float glow = exp( -r2 * 5 ) * rim * ( 0.35 + 0.65 * Drift( t * 0.9, row * 57 ) );
			light = lerp( float3( 1, 0.66, 0.28 ), Pale, glow ) * glow * 1.5;
			cover = glow * 0.15;
			soft = 2;
		}
		else
		{
			float r = sqrt( r2 ), around = atan2( v, u ) / 6.2832;
			// It turns, more slowly the further out
			float3 swirl = g_tVeins.SampleLevel( g_sTrilinearWrap, float2( around + r * 0.9 - t * 0.03, r * 0.3 + row - t * 0.03 ), 1 ).rgb
				+ g_tVeins.SampleLevel( g_sTrilinearWrap, float2( around * 2 - r * 1.3 + t * 0.02, r * 0.22 + row * 3 + t * 0.02 ), 1 ).rgb;
			float beat = 0.8 + 0.2 * sin( t * 0.7 + row * 31 );
			float heart = exp( -r2 * 14 ), haze = exp( -r2 * 3.2 ) * rim;
			light = ( Pale * heart * 0.3 + Mild( swirl ) * haze * 0.28 ) * beat;
			cover = heart * 0.2 + haze * 0.1;
			soft = 10;
		}
	}

	// It comes up here and there first
	float shown = i.vVertexColor.a, last = Drift( ( kind <= VEIL ? u * 3 : row * 9 ), row * 17 ) * 0.6;
	float amount = there * smoothstep( last, last + 0.4, shown );
	// Far off there's so much of it behind each other that little of each will do
	float off = saturate( ( distance( here, g_vCameraPositionWs ) - 400 ) / 3200 );
	amount *= lerp( 1, kind == VEIL ? 0.12 : 0.4, sqrt( off ) );
	// And ends softly where it touches something
	if ( Depth::GetNormalized( i.vPositionSs.xy ) > 0.0000001 )
		amount *= saturate( distance( Depth::GetWorldPosition( i.vPositionSs.xy ), here ) / soft );
	if ( g_bFogEnabled )
		amount *= Fog::Transmittance( here, i.vPositionSs.xy, 1 );
	clip( amount - 0.002 );

	return float4( light * g_flShine * amount, saturate( cover * g_flCover * amount ) );
}

// crazytaxi_sky: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Crazy Taxi's sky: its dome (solla) and horizon ring (enkei4) as the game draws them around the camera";
// HEADER: Version = 1;
//
// The game (FUN_004DC580) draws the two sky models of common polDC0 every frame translated to the camera, scaled by 2,
// before the world and without depth, so everything draws over them; on the PowerVR the opaque dome lands first and the
// translucent ring over it. Seen from the camera only directions matter, so this sky pass casts each pixel's view ray
// against the models' own triangles (handed over in a float texture) and shades what it meets, textured as the models'
// headers say. The engine draws it behind everything, as the game does.

#include "sbox/pass.slangh"

Mode( Forward );

#include "vr_common_features.fxc"

#include "system.fxc"
#include "vr_common.fxc"

struct VS_INPUT
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PS_INPUT
{
	float3 vPositionWs : TEXCOORD1;

	#if ( PROGRAM == VFX_PROGRAM_VS )
		float4 vPositionPs : SV_Position;
	#endif
	#if ( PROGRAM == VFX_PROGRAM_PS )
		float4 vPositionSs : SV_Position;
	#endif
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "system.fxc"

[shader( "vertex" )] PS_INPUT MainVs( const VS_INPUT i )
{
	PS_INPUT o;
	float flSkyboxScale = g_flNearPlane + g_flFarPlane;
	float3 vPositionWs = g_vCameraPositionWs.xyz + i.vPositionOs.xyz * flSkyboxScale;
	o.vPositionPs = Position3WsToPs( vPositionWs );
	o.vPositionWs = vPositionWs;
	return o;
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );

BoolAttribute( sky, true );

SamplerState g_sWrap < Filter( Bilinear ); AddressU( WRAP ); AddressV( WRAP ); >;   // both models' TSP filter mode is bilinear

CreateInputTexture2D( Dome, Srgb, 8, "None", "", "Sky,10/10", Default4( 0, 0, 0, 1 ) );
Texture2D g_tDome < Channel( RGBA, Box( Dome ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
CreateInputTexture2D( Ring, Srgb, 8, "None", "", "Sky,10/20", Default4( 0, 0, 0, 0 ) );
Texture2D g_tRing < Channel( RGBA, Box( Ring ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
// Five texels per triangle (one row each): corner A, B, C (game space), then uv A and B, then uv C
CreateInputTexture2D( Tris, Linear, 8, "None", "", "Sky,10/30", Default4( 0, 0, 0, 0 ) );
Texture2D g_tTris < Channel( RGBA, Box( Tris ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;

float g_flTriCount < Default( 0 ); >;
float g_flDomeTris < Default( 0 ); >;      // the first ones are the dome's, the rest the ring's
float4 g_vDomeTint < Default4( 1, 1, 1, 1 ); >;   // face colour R, G, B, A
float4 g_vRingTint < Default4( 1, 1, 1, 1 ); >;
float4 g_vDomeUvMode < Default4( 0, 0, 0, 0 ); >; // flip U, flip V, clamp U, clamp V (the TSP word's bits)
float4 g_vRingUvMode < Default4( 0, 0, 0, 0 ); >;
float2 g_vDomeSize < Default2( 1, 1 ); >;
float2 g_vRingSize < Default2( 1, 1 ); >;

struct PS_OUTPUT
{
	float4 vColor0 : SV_Target0;
};

// Clamped and mirrored axes keep the filter half a texel inside, as the hardware's clamp and mirror do
float Axis( float t, float flip, float clampIt, float size )
{
	float h = 0.5 / size;
	if ( clampIt > 0.5 ) return clamp( t, h, 1 - h );
	if ( flip > 0.5 )
	{
		float m = t - 2 * floor( t * 0.5 );
		return clamp( m > 1 ? 2 - m : m, h, 1 - h );
	}
	return t;
}

float2 Uv( float2 uv, float4 mode, float2 size ) { return float2( Axis( uv.x, mode.x, mode.z, size.x ), Axis( uv.y, mode.y, mode.w, size.y ) ); }

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	PS_OUTPUT o;
	float3 ray = normalize( i.vPositionWs - g_vCameraPositionWs );
	// Engine (X, Y, Z) is the game's (-z, -x, y)
	float3 d = float3( -ray.y, ray.z, -ray.x );
	// Below the models there's nothing: the game clears the screen to black (FUN_004A0D40, FUN_0049FBE0)

	float domeT = 1e30, ringT = 1e30;
	float2 domeUv = 0, ringUv = 0;
	int count = (int)g_flTriCount, dome = (int)g_flDomeTris;
	for ( int t = 0; t < count; t++ )
	{
		float3 a = g_tTris.Load( int3( 0, t, 0 ) ).xyz;
		float3 b = g_tTris.Load( int3( 1, t, 0 ) ).xyz;
		float3 c = g_tTris.Load( int3( 2, t, 0 ) ).xyz;
		float3 e1 = b - a, e2 = c - a;
		float3 p = cross( d, e2 );
		float det = dot( e1, p );
		if ( abs( det ) < 1e-6 ) continue;
		float3 s = -a;
		float u = dot( s, p ) / det;
		if ( u < 0 || u > 1 ) continue;
		float3 q = cross( s, e1 );
		float v = dot( d, q ) / det;
		if ( v < 0 || u + v > 1 ) continue;
		float dist = dot( e2, q ) / det;
		if ( dist <= 0 ) continue;
		float4 ab = g_tTris.Load( int3( 3, t, 0 ) );
		float2 tc = g_tTris.Load( int3( 4, t, 0 ) ).xy;
		float2 uv = ab.xy * ( 1 - u - v ) + ab.zw * u + tc * v;
		if ( t < dome ) { if ( dist < domeT ) { domeT = dist; domeUv = uv; } }
		else if ( dist < ringT ) { ringT = dist; ringUv = uv; }
	}

	float3 color = 0;
	if ( domeT < 1e29 ) color = g_tDome.SampleLevel( g_sWrap, Uv( domeUv, g_vDomeUvMode, g_vDomeSize ), 0 ).rgb * g_vDomeTint.rgb;
	if ( ringT < 1e29 )
	{
		float4 r = g_tRing.SampleLevel( g_sWrap, Uv( ringUv, g_vRingUvMode, g_vRingSize ), 0 ) * g_vRingTint;
		color = lerp( color, r.rgb, r.a );
	}
	o.vColor0 = float4( color, 1 );
	return o;
}

#endif // PS

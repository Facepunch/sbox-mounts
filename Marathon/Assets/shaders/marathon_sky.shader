// The sky over a map: overcast lit by the sun behind it, with the game's planets faint in it. The cloud noise, the
// planets' surfaces and where they stand are the game's; its colours are filled in by the running game, so those are
// the mount's. See docs/maps.md and Code/Game/MapSky.cs.
// HEADER: DevShader = true;
// HEADER: Description = "Marathon sky";
// HEADER: Version = 1;

#include "sbox/pass.slangh"

Mode( Forward );

#include "sbox/features.slangh"
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PS_INPUT
{
	float3 vPositionWs : TEXCOORD1;

	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

#define IS_SPRITECARD 1
#include "sbox/system.slangh"

[shader( "vertex" )] PS_INPUT MainVs( const VS_INPUT i )
{
	PS_INPUT o;
	float3 vPositionWs = g_vCameraPositionWs.xyz + i.vPositionOs.xyz * ( g_flNearPlane + g_flFarPlane );
	o.vPositionPs = Position3WsToPs( vPositionWs );
	o.vPositionWs = vPositionWs;
	return o;
}

#include "sbox/lighting.slangh"

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );

BoolAttribute( sky, true );

CreateInputTexture2D( TextureClouds, Linear, 8, "", "", "Sky", Default3( 1.0, 1.0, 1.0 ) );
Texture2D g_tClouds < Channel( RGBA, Box( TextureClouds ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
CreateInputTexture2D( TexturePlanet0, Linear, 8, "", "", "Sky", Default3( 1.0, 1.0, 1.0 ) );
Texture2D g_tPlanet0 < Channel( RGBA, Box( TexturePlanet0 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
CreateInputTexture2D( TexturePlanet1, Linear, 8, "", "", "Sky", Default3( 1.0, 1.0, 1.0 ) );
Texture2D g_tPlanet1 < Channel( RGBA, Box( TexturePlanet1 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;

float3 g_vZenith < UiGroup( "Sky" ); Default3( 0.1, 0.15, 0.2 ); >;
float3 g_vHorizon < UiGroup( "Sky" ); Default3( 0.2, 0.25, 0.3 ); >;
float3 g_vGlow < UiGroup( "Sky" ); Default3( 0.3, 0.3, 0.3 ); >;
float4 g_vCover < UiGroup( "Sky" ); Default4( 0.5, 1.0, 0.0, 0.0 ); >;     // how deep the clouds' shade is, their size, the sun's disc
float4 g_vPlanet0 < UiGroup( "Sky" ); Default4( 0, 0, 1, 0 ); >;         // direction, sine of the radius
float4 g_vPlanet1 < UiGroup( "Sky" ); Default4( 0, 0, 1, 0 ); >;
float4 g_vTint0 < UiGroup( "Sky" ); Default4( 1, 1, 1, 0 ); >;             // colour, how much it shows
float4 g_vTint1 < UiGroup( "Sky" ); Default4( 1, 1, 1, 0 ); >;

float Lumps( float2 at )
{
	return g_tClouds.SampleLevel( g_sBilinearWrap, at, 0 ).r * 0.55 + g_tClouds.SampleLevel( g_sBilinearWrap, at * 2.3 + 0.37, 0 ).r * 0.3
		+ g_tClouds.SampleLevel( g_sBilinearWrap, at * 5.9 + 0.71, 0 ).r * 0.15;
}

float3 Planet( float3 behind, float3 ray, float3 sun, float4 place, float4 tint, Texture2D surface, float veil )
{
	float along = dot( ray, place.xyz ), off = 1.0 - along * along, radius2 = place.w * place.w;
	if ( place.w <= 0.0 || along <= 0.0 || off >= radius2 ) return behind;
	float3 n = ( ray * ( along - sqrt( radius2 - off ) ) - place.xyz ) / place.w;
	// Its poles lean.
	float3 pole = normalize( float3( 0.35, 0.2, 0.9 ) ), side = normalize( cross( pole, float3( 0, 1, 0 ) ) ), front = cross( side, pole );
	float2 uv = float2( atan2( dot( n, side ), dot( n, front ) ) / 6.2831853 + 0.5, acos( clamp( dot( n, pole ), -1.0, 1.0 ) ) / 3.14159265 );
	float3 color = surface.SampleLevel( g_sBilinearWrap, uv, 0 ).rgb * tint.rgb * ( 0.45 + 0.75 * saturate( dot( n, sun ) * 0.5 + 0.5 ) );
	float edge = saturate( ( place.w - sqrt( off ) ) / ( place.w * 0.03 ) );
	return lerp( behind, color + behind * 0.35, edge * tint.a * veil );
}

struct PS_OUTPUT
{
	float4 vColor0 : SV_Target0;
};

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	PS_OUTPUT o;
	float3 ray = normalize( i.vPositionWs - g_vCameraPositionWs );
	float3 sun = -g_DirectionalLightDirection.xyz;
	sun = dot( sun, sun ) > 0.0 ? normalize( sun ) : float3( 0, 0, 1 );
	float up = saturate( ray.z ), toSun = saturate( dot( ray, sun ) );

	// A layer of cloud far above: it draws together towards the horizon and is lost in the haze there.
	float2 at = ray.xy / ( up + 0.14 ) * 0.055 * g_vCover.y;
	float wind = g_flTime * 0.00035;
	float lumps = smoothstep( 0.3, 0.75, Lumps( at + float2( wind, wind * 0.6 ) ) );
	float layer = g_vCover.x * smoothstep( 0.0, 0.22, up );

	float3 color = lerp( g_vHorizon, g_vZenith, pow( up, 0.55 ) );
	float glow = 0.45 * pow( toSun, 2.5 ) + 0.55 * pow( toSun, 14.0 );
	color += g_vGlow * glow;
	color = Planet( color, ray, sun, g_vPlanet1, g_vTint1, g_tPlanet1, 1.0 - 0.6 * lumps * layer );
	color = Planet( color, ray, sun, g_vPlanet0, g_vTint0, g_tPlanet0, 1.0 - 0.6 * lumps * layer );
	color *= lerp( 1.0, lerp( 0.55, 1.4, lumps ), layer );
	// The sun itself, a pale disc through the cloud.
	color += g_vGlow * g_vCover.z * smoothstep( 0.99985, 0.99992, dot( ray, sun ) ) * ( 1.0 - 0.7 * lumps * layer );

	// The map's fog isn't laid over it: that would hide the clouds, and the haze low down is in its colours already.
	o.vColor0 = float4( color, 1.0 );
	return o;
}

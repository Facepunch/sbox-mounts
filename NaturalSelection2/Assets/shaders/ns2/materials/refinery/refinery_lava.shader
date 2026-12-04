//=============================================================================
// Port of NS2 ns2/materials/refinery/refinery_lava.surface_shader
//                                                  //Made by RuneStorm, feel free to use :D
//
//     float showDecals = decals;
//
//     lava1 = LavaTexture ( uv * ( .5,  .5 ) + (time *  .06,  time *  0.04) * ScrollSpeedMultiplier )
//     lava2 = LavaTexture ( uv * (-.35, .35) + (time * -.01,  time * -0.03) * ScrollSpeedMultiplier )
//     lava3 = LavaTexture ( uv * ( 1,  -1  ) + (time *  .001, time * -0.06) * ScrollSpeedMultiplier )
//
//     noise = NoiseTexture( uv * (-.15, .15) + (time *  .003, time * -0.05) * S ).r
//           + NoiseTexture( uv * ( .25, .25) + (time * -.002, time *  0.04) * S ).r
//
//     blend = (lava1 * .2) + (clamp((lava2 - .95 * 2), 0, 1) + (lava3 * .2)) + (noise * .2);
//
//     material.wsOffset = input.wsNormal * (sin(time * 0.4) * WaveIntensity);
//     material.albedo   = blend * SurfaceTint + SurfaceTintDark;
//     material.emissive = (blend * SurfaceTint) * GlowIntensity;
//     material.id       = showDecals;
//
// The walkable lava surface on Refinery. Writes ALBEDO, so unlike the vfx lava
// pools this is a real lit, depth-writing deferred surface - it occludes, takes
// decals and receives shadows - with the emissive term riding on top. Built on
// the level_emissive template for that reason.
//
// NOTE: ns2/materials/origin/origin_lava.surface_shader is BYTE IDENTICAL to
// this one (verified by hash), so Assets/shaders/ns2/materials/origin/origin_lava.shader
// is a deliberate duplicate of this file. Keep the two in sync.
//
// Three samples of one lava map at different scales, two of them mirrored
// (negative tiling), plus two noise samples, all panning at different rates.
// That is purely to defeat visible tiling on a large flat surface.
//
// PORTED AS AUTHORED, INCLUDING A BUG: clamp((lava2 - .95 * 2), 0, 1) is
// clamp(lava2 - 1.9, 0, 1) because * binds tighter than -. lava2 comes from a
// 0..1 texture, so that term is ALWAYS ZERO and the second lava layer
// contributes nothing. The author almost certainly meant
// clamp((lava2 - .95) * 2, 0, 1), a hot-spot isolation. "Fixing" it would make
// Refinery's lava visibly brighter and more contrasty than it is in NS2, so it
// is left exactly as shipped.
//
// wsOffset makes the whole surface breathe: a global sin(time * 0.4) with no
// spatial term, so it is a slow uniform swell rather than a wave. WaveIntensity
// is authored in metres (0.08 on refinery_lavaground), converted to inches.
//
// material.id carries the decal-receive flag (0.5 = no decals). s&box has no
// equivalent channel, so it is ignored here as elsewhere in the port.
//
// Real values from refinery_lavaground.material: SurfaceTint (0.1, 0.02, 0),
// GlowIntensity 48, ScrollSpeedMultiplier 0.5, WaveIntensity 0.08, decals 0.5.
// GlowIntensity that high against a near-black tint is what gives the deep
// red-orange HDR bloom.
//=============================================================================

// HEADER: Description = "NS2 Refinery Lava";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#ifndef S_ALPHA_TEST
#define S_ALPHA_TEST 0
#endif

#ifndef S_TRANSLUCENT
#define S_TRANSLUCENT 0
#endif

#include "sbox/shared.slangh"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

float g_flWaveIntensity < UiGroup( ",0/,0/0" ); Default1( 0.05 ); Range1( 0, 16 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );

	// Spark: material.wsOffset = wsNormal * (sin(time * 0.4) * WaveIntensity),
	// authored in metres.
	o.vPositionWs.xyz += o.vNormalWs.xyz * ( sin( g_flTime * 0.4 ) * g_flWaveIntensity * 40.0 );
	o.vPositionPs = Position3WsToPs( o.vPositionWs.xyz );

	return FinalizeVertex( o );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
#include "include/ns2.hlsl"

// twoSided in the original.
RenderState( CullMode, NONE );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( LavaTexture,  Linear, 8, "None", "_color", ",0/,0/0", Default3( 0.0, 0.0, 0.0 ) );
CreateInputTexture2D( NoiseTexture, Linear, 8, "None", "_noise", ",0/,0/0", Default3( 0.0, 0.0, 0.0 ) );

Texture2D g_tLavaTexture  < Channel( RGBA, Box( LavaTexture ),  Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
Texture2D g_tNoiseTexture < Channel( RGBA, Box( NoiseTexture ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

float3 g_vSurfaceTint     < UiGroup( ",0/,0/0" ); Default3( 0.1, 0.02, 0.0 ); >;
float3 g_vSurfaceTintDark < UiGroup( ",0/,0/0" ); Default3( 0.0, 0.0, 0.0 ); >;
float g_flGlowIntensity         < UiGroup( ",0/,0/0" ); Default1( 1.0 ); Range1( 0, 128 ); >;
float g_flScrollSpeedMultiplier < UiGroup( ",0/,0/0" ); Default1( 1.0 ); Range1( 0, 16 ); >;
float g_flDecals                < UiGroup( ",0/,0/0" ); Default1( 0.0 ); Range1( 0, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float t = g_flTime;
	float s = g_flScrollSpeedMultiplier;

	float3 lava1 = Ns2SrgbToLinear( Tex2DS( g_tLavaTexture, g_sWrap, uv * float2(  0.5,  0.5  ) + float2( t *  0.06,  t *  0.04 ) * s ).rgb );
	float3 lava2 = Ns2SrgbToLinear( Tex2DS( g_tLavaTexture, g_sWrap, uv * float2( -0.35, 0.35 ) + float2( t * -0.01,  t * -0.03 ) * s ).rgb );
	float3 lava3 = Ns2SrgbToLinear( Tex2DS( g_tLavaTexture, g_sWrap, uv * float2(  1.0, -1.0  ) + float2( t *  0.001, t * -0.06 ) * s ).rgb );

	float noise = Ns2SrgbToLinear( Tex2DS( g_tNoiseTexture, g_sWrap, uv * float2( -0.15, 0.15 ) + float2( t *  0.003, t * -0.05 ) * s ).rgb ).r
	            + Ns2SrgbToLinear( Tex2DS( g_tNoiseTexture, g_sWrap, uv * float2(  0.25, 0.25 ) + float2( t * -0.002, t *  0.04 ) * s ).rgb ).r;

	// See header: (lava2 - .95 * 2) is (lava2 - 1.9) in the original, so this
	// clamp is always 0. Reproduced verbatim.
	float3 blend = ( lava1 * 0.2 ) + ( clamp( ( lava2 - 0.95 * 2.0 ), 0.0, 1.0 ) + ( lava3 * 0.2 ) ) + ( noise * 0.2 );

	float3 albedo = blend * g_vSurfaceTint + g_vSurfaceTintDark;
	float3 emissive = ( blend * g_vSurfaceTint ) * g_flGlowIntensity;

	Material m = Material::Init();

	// The original writes no specular or gloss, so Spark leaves both at zero.
	Ns2ApplySpecularGloss( m, albedo, float3( 0.0, 0.0, 0.0 ), 0.0 );

	m.Emission = emissive;
	m.Opacity = 1.0;
	m.AmbientOcclusion = 1.0;
	m.TintMask = 1.0;
	m.Normal = i.vNormalWs;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = uv;

	return ShadingModelStandard::Shade( i, m );
}
#endif

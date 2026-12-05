// jediacademy_stage: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Jedi Academy script base stage";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "common/features.hlsl"
Feature( F_TRANSLUCENT, 0..1, "Rendering" );
Feature( F_ALPHA_TEST, 0..1, "Rendering" );
Feature( F_JKA_BLEND, 0..5( 0="Opaque", 1="Alpha", 2="Additive", 3="Alpha Additive", 4="Multiply", 5="Double Multiply" ), "Jedi Academy" );
Feature( F_JKA_CULL, 0..2( 0="Default", 1="Two Sided", 2="Inverse" ), "Jedi Academy" );
Feature( F_JKA_DEPTH_WRITE, 0..1, "Jedi Academy" );

#define BLEND_MODE_ALREADY_SET 1
#include "common/shared.hlsl"

struct VertexInput
{
	#include "common/vertexinput.hlsl"

};
struct PixelInput
{
	#include "common/pixelinput.hlsl"

};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"
[shader( "vertex" )] PixelInput MainVs( VertexInput i ) { return FinalizeVertex( ProcessVertex( i ) ); }

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
	#include "common/pixel.hlsl"
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
    StaticCombo( S_JKA_BLEND, F_JKA_BLEND, Sys( ALL ) );
    StaticCombo( S_JKA_CULL, F_JKA_CULL, Sys( ALL ) );
    StaticCombo( S_JKA_DEPTH_WRITE, F_JKA_DEPTH_WRITE, Sys( ALL ) );
	CreateInputTexture2D( TextureColor, Srgb, 8, "None", "_color", "Material", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	SamplerState JkaRepeat < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState JkaClamp < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( CLAMP ); AddressV( CLAMP ); >;
    int g_nJkaLit < Default( 1 ); >;
	int g_nJkaClamp < Default( 0 ); >;
	int g_nJkaAlphaTest < Default( 0 ); >;
	float4 g_vJkaTint < Default4( 1, 1, 1, 1 ); >;
    float4 g_vJkaEffectTint < Attribute( "JkaEffectTint" ); Default4( 1, 1, 1, 1 ); >;
	int g_nJkaRgbKind < Default( 0 ); >;
	float4 g_nJkaRgbWave < Default4( 1, 0, 0, 0 ); >;
	int g_nJkaAlphaKind < Default( 0 ); >;
	float4 g_nJkaAlphaWave < Default4( 1, 0, 0, 0 ); >;
	int g_nJkaTc0 < Default( 0 ); >; float4 g_vJkaTc0 < Default4( 0, 0, 0, 0 ); >; float4 g_vJkaExtra0 < Default4( 0, 0, 0, 0 ); >;
	int g_nJkaTc1 < Default( 0 ); >; float4 g_vJkaTc1 < Default4( 0, 0, 0, 0 ); >; float4 g_vJkaExtra1 < Default4( 0, 0, 0, 0 ); >;
	int g_nJkaTc2 < Default( 0 ); >; float4 g_vJkaTc2 < Default4( 0, 0, 0, 0 ); >; float4 g_vJkaExtra2 < Default4( 0, 0, 0, 0 ); >;
	int g_nJkaTc3 < Default( 0 ); >; float4 g_vJkaTc3 < Default4( 0, 0, 0, 0 ); >; float4 g_vJkaExtra3 < Default4( 0, 0, 0, 0 ); >;
	RenderState( CullMode, S_JKA_CULL == 1 ? NONE : (S_JKA_CULL == 2 ? FRONT : DEFAULT) );
	RenderState( DepthWriteEnable, S_JKA_DEPTH_WRITE );
	#if S_JKA_BLEND != 0
		RenderState( BlendEnable, true );
		RenderState( SrcBlend, S_JKA_BLEND >= 4 ? DST_COLOR : (S_JKA_BLEND == 2 ? ONE : SRC_ALPHA) );
		RenderState( DstBlend, S_JKA_BLEND == 4 ? ZERO : (S_JKA_BLEND == 5 ? SRC_COLOR : (S_JKA_BLEND == 1 ? INV_SRC_ALPHA : ONE)) );
		RenderState( BlendOp, ADD );
	#endif

	float Wave( int kind, float4 p )
	{
		if ( kind == 0 ) return 1;
		float phase = frac( p.z + g_flTime * p.w );
		float value = sin( phase * 6.28318530718 );
		if ( kind == 2 ) value = phase < 0.5 ? 1 : -1;
		if ( kind == 3 ) value = 1 - 4 * abs( frac( phase + 0.25 ) - 0.5 );
		if ( kind == 4 ) value = phase;
		if ( kind == 5 ) value = 1 - phase;
		return p.x + p.y * value;
	}
	float2 TcMod( float2 uv, int kind, float4 p, float4 extra )
	{
		if ( kind == 1 ) return uv + frac( p.xy * g_flTime );
		if ( kind == 2 ) return uv * p.xy;
		if ( kind == 3 )
		{
			float angle = -p.x * g_flTime * 0.01745329252;
			float2 center = uv - 0.5;
			return float2( center.x * cos( angle ) - center.y * sin( angle ), center.x * sin( angle ) + center.y * cos( angle ) ) + 0.5;
		}
		if ( kind == 4 ) return float2( uv.x * p.x + uv.y * p.z, uv.x * p.y + uv.y * p.w ) + extra.xy;
		if ( kind == 5 )
		{
			float wave = Wave( (int)p.x, float4( p.yzw, extra.x ) );
			float scale = abs( wave ) > 0.00001 ? 1.0 / wave : 1;
			return (uv - 0.5) * scale + 0.5;
		}
		return uv;
	}

	[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		uv = TcMod( uv, g_nJkaTc0, g_vJkaTc0, g_vJkaExtra0 );
		uv = TcMod( uv, g_nJkaTc1, g_vJkaTc1, g_vJkaExtra1 );
		uv = TcMod( uv, g_nJkaTc2, g_vJkaTc2, g_vJkaExtra2 );
		uv = TcMod( uv, g_nJkaTc3, g_vJkaTc3, g_vJkaExtra3 );
		float4 texel = g_nJkaClamp != 0 ? g_tColor.Sample( JkaClamp, uv ) : g_tColor.Sample( JkaRepeat, uv );
		texel *= g_vJkaTint;
		texel *= g_vJkaEffectTint;
		texel.rgb *= saturate( Wave( g_nJkaRgbKind, g_nJkaRgbWave ) );
		texel.a *= saturate( Wave( g_nJkaAlphaKind, g_nJkaAlphaWave ) );
		if ( g_nJkaAlphaTest == 1 ) clip( texel.a > 0 ? 1 : -1 );
		if ( g_nJkaAlphaTest == 2 ) clip( texel.a < 128.0 / 255.0 ? 1 : -1 );
		if ( g_nJkaAlphaTest == 3 ) clip( texel.a >= 128.0 / 255.0 ? 1 : -1 );
		if ( g_nJkaAlphaTest == 4 ) clip( texel.a >= 192.0 / 255.0 ? 1 : -1 );
		Material m = Material::Init( i );
		m.Albedo = g_nJkaLit != 0 ? texel.rgb : float3( 0, 0, 0 );
		m.Emission = g_nJkaLit != 0 ? float3( 0, 0, 0 ) : texel.rgb;
		m.Roughness = 1; m.Metalness = 0;
		// Raven's tests above are exact; avoid the standard 0.5 coverage test clipping LT128 again.
		m.Opacity = g_nJkaAlphaTest != 0 ? 1 : texel.a;
		#if !S_TRANSLUCENT
			m.Opacity = 1;
		#endif
		float4 result = g_nJkaLit != 0 ? ShadingModelStandard::Shade( i, m ) : float4( texel.rgb, texel.a );
		#if S_TRANSLUCENT
			result.a = texel.a;
		#endif
		return result;
	}

#endif // PS


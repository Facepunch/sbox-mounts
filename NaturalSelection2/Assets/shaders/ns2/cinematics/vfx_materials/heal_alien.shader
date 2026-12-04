// HEADER: Description = "NS2 heal_alien";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
#include "sbox/shared.slangh"
struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};
struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "include/surface_vertex.hlsl"
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flTimeLastHealed < Default1( 0 ); >;
float g_flHealAge < Attribute( "Ns2HealAge" ); Default1( -1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( .2, .4, .05 );
	const float animationDuration = 2;
	const float pulseAnimationDuration = 0.7;
	float t = g_flHealAge >= 0 ? g_flHealAge : g_flTime - g_flTimeLastHealed;
	float animFraction = 1 - clamp( t / animationDuration, 0, 1 );
	float pulseAnimFraction = 1 - clamp( t / pulseAnimationDuration, 0, 1 );
	float3 noise = Tex2DS( g_tNoiseMap, g_sWrap, i.vTextureCoords.xy + float2( 0.3, -0.3 ) * g_flTime ).rgb;
	float3 veins = Tex2DS( g_tNoiseMap, g_sWrap, i.vTextureCoords.xy * 1.2 ).rgb;
	emission = ( veins * .35 + pow( veins * noise, 2 ) * 30 * pulseAnimFraction * float3( 1, 1, 0 ) ) * tint * animFraction;
	return float4( emission, opacity );
}
#endif

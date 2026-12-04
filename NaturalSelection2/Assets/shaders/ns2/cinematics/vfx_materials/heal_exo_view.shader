// HEADER: Description = "NS2 heal_exo_view";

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
	float3 vSparkPosition : TEXCOORD14;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vSparkPosition = v.vPositionOs.yzx / 40.0;
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "include/emissive_pass.hlsl"
RenderState( DstBlend, ONE );

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Particles, Linear, 8, "None", "_particles", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tParticles < Channel( RGBA, Box( Particles ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flTimeLastHealed < Default1( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float opacity = 1;
	const float3 tint = float3( 0.02, 0.02, .3 );
	const float animationDuration = 2;
	const float pulseAnimationDuration = 0.6;
	float t = g_flTime - g_flTimeLastHealed;
	float animFraction = 1 - clamp( t / animationDuration, 0, 1 );
	float pulseAnimFraction = 1 - clamp( t / pulseAnimationDuration, 0, 1 );
	float3 noise = Tex2DS( g_tParticles, g_sWrap, i.vTextureCoords.xy * 12 + float2( g_flTime * 1, 1.3 * g_flTime ) ).rgb;
	float3 circuit = Tex2DS( g_tNoiseMap, g_sWrap, i.vTextureCoords.xy * 0.8 + float2( 2, 2 ) ).rgb;
	float mask = 1;
	if ( i.vSparkPosition.z < 0.55 )
	{
		mask = 0;
	}
	emission = ( circuit * tint + pow( circuit * noise, 2.3 ) * 5 * pulseAnimFraction * float3( 0.5, 0.8, 1 ) ) *
			   animFraction * mask;
	return float4( emission, opacity );
}
#endif

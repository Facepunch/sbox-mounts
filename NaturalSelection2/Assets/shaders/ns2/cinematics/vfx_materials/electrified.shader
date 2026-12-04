// HEADER: Description = "NS2 electrified";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#define CUSTOM_MATERIAL_INPUTS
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
#include "include/surface_lighting.hlsl"

CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_noiseMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNoiseMap < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flEnzymeTime < Default1( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	const float3 tint = float3( 1, 1, 3 );
	float t = g_flTime - g_flEnzymeTime;
	float3 noise = Tex2DS( g_tNoiseMap, g_sWrap,
						   ( i.vTextureCoords.xy + float2( g_flTime * -.07, g_flTime * .1 ) ) * float2( 3, 3.5 ) )
					   .rgb;
	float3 noise2 = Tex2DS( g_tNoiseMap, g_sWrap,
							( i.vTextureCoords.xy + float2( g_flTime * .17, g_flTime * -.1 ) ) * float2( 5, 5.3 ) )
						.rgb;
	emission = ( noise2 * noise ) * tint + float3( 1, 1, 1 );
	sparkAlbedo = ( noise2 * noise ) * tint;
	opacity = ( noise2.r * noise.r );
	clip( opacity - 0.5 );
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

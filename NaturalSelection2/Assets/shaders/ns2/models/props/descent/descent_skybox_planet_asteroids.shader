// HEADER: Description = "NS2 descent_skybox_planet_asteroids";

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

CreateInputTexture2D( AlbedoMap, Linear, 8, "None", "_albedoMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tAlbedoMap < Channel( RGBA, Box( AlbedoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	float3 tint = float3( 1, 1, 1 );
	float4 albed = Tex2DS( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy * float2( 45, 6 ) + float2( g_flTime * .01, 0 ) );
	float4 albed2 = Tex2DS( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy * float2( 28, 4 ) + float2( g_flTime * .01, 0 ) );
	float4 albed3 = Tex2DS( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy * float2( 268, 20 ) + float2( g_flTime * .2, 0 ) );
	sparkAlbedo = albed.g * albed2.g * tint;
	emission = tint * ( albed.g + albed2.g + albed3.g );
	opacity = albed.b + albed2.b;
	clip( opacity - 0.5 );
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

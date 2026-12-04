// HEADER: Description = "NS2 strobe_grad";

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

RenderState( CullMode, NONE );

CreateInputTexture2D( AlbedoMap, Linear, 8, "None", "_albedoMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tAlbedoMap < Channel( RGBA, Box( AlbedoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_emissiveMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( ScrollingMask, Linear, 8, "None", "_scrollingMask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tScrollingMask < Channel( RGBA, Box( ScrollingMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normalMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNormalMap < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	float4 albedo = SampleSrgb( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy );
	float shininess = albedo.a * 20;
	float glossiness = 20;
	float3 mask = SampleSrgb( g_tScrollingMask, g_sWrap, i.vTextureCoords.xy ).rgb;
	float2 movement = i.vTextureCoords.xy + float2( 0, g_flTime * -0.75 );
	sparkAlbedo = albedo.rgb;
	emission = SampleSrgb( g_tEmissiveMap, g_sWrap, movement ).rgb * mask;
	sparkNormal = Ns2DecodeNormal( SampleSrgb( g_tNormalMap, g_sWrap, i.vTextureCoords.xy ) );
	sparkSpecular = albedo.rgb * shininess;
	sparkGloss = glossiness / 255.0;
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

// HEADER: Description = "NS2 snow_splat";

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
#include "include/surface_lighting.hlsl"

CreateInputTexture2D( AlbedoMap, Linear, 8, "None", "_albedoMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tAlbedoMap < Channel( RGBA, Box( AlbedoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flIntensity < Default1( 1.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	float2 texCoord = i.vSparkPosition.xz;
	float3 map = Tex2DS( g_tAlbedoMap, g_sWrap, texCoord ).rgb;
	float amount = Tex2DS( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy ).a;
	sparkAlbedo = map;
	opacity = saturate( amount * 0.4 ) * g_flIntensity;
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

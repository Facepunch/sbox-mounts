// HEADER: Description = "NS2 skulkview";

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

CreateInputTexture2D( MaterialAlbedoMap, Linear, 8, "None", "_materialAlbedoMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tMaterialAlbedoMap < Channel( RGBA, Box( MaterialAlbedoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( MaterialNormalMap, Linear, 8, "None", "_materialNormalMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tMaterialNormalMap < Channel( RGBA, Box( MaterialNormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( MaterialSpecularMap, Linear, 8, "None", "_materialSpecularMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tMaterialSpecularMap < Channel( RGBA, Box( MaterialSpecularMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( BloodMap, Linear, 8, "None", "_bloodMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tBloodMap < Channel( RGBA, Box( BloodMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flAttackTime < Default1( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	float4 specularGloss = Tex2DS( g_tMaterialSpecularMap, g_sWrap, i.vTextureCoords.xy );
	const float speed = 0.5;
	const float albedoScrollSpeed = 0.1;
	const float opacityScrollSpeed1 = 0.1;
	const float opacityScrollSpeed2 = 0.5;
	const float maxBloodAmount = 0.75;
	float bloodAmount = saturate( 1 - ( g_flTime - g_flAttackTime ) * speed );
	float2 opacityTexCoord1 = i.vTextureCoords.xy * float2( 1.1, 0.5 ) - float2( 0, g_flTime * opacityScrollSpeed1 );
	float2 opacityTexCoord2 = i.vTextureCoords.xy * float2( 1.8, 1.4 ) - float2( 0, g_flTime * opacityScrollSpeed2 );
	float bloodOpacity =
		Tex2DS( g_tBloodMap, g_sWrap, opacityTexCoord1 ).a * Tex2DS( g_tBloodMap, g_sWrap, opacityTexCoord2 ).a;
	if ( bloodOpacity > 2 - bloodAmount - maxBloodAmount )
	{
		float2 t1 = i.vTextureCoords.xy * float2( 2.5, 1.8 ) - float2( 0, g_flTime * albedoScrollSpeed );
		sparkAlbedo = Tex2DS( g_tBloodMap, g_sWrap, t1 ).rgb;
	}
	else
	{
		sparkAlbedo = Tex2DS( g_tMaterialAlbedoMap, g_sWrap, i.vTextureCoords.xy ).rgb;
	}
	sparkSpecular = specularGloss.rgb;
	sparkNormal = Ns2DecodeNormal( Tex2DS( g_tMaterialNormalMap, g_sWrap, i.vTextureCoords.xy ) );
	sparkGloss = specularGloss.a;
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

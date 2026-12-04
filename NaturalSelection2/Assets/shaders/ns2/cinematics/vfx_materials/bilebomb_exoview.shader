// HEADER: Description = "NS2 bilebomb_exoview";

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
CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normalMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tNormalMap < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_EmissiveMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( ShaderMask, Linear, 8, "None", "_shaderMask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tShaderMask < Channel( RGBA, Box( ShaderMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	const float3 tint = float3( .4, .42, .12 );
	const float3 tint2 = float3( 50, 12, 1 );
	const float textureScale = 5;
	float3 bubbles = SampleSrgb( g_tEmissiveMap, g_sWrap, i.vTextureCoords.xy * 15 ).rgb;
	float3 Noisenormal = Ns2DecodeNormal( SampleSrgb(
		g_tNormalMap, g_sWrap, i.vTextureCoords.xy * textureScale + float2( g_flTime * .01, g_flTime * .04 ) ) );
	float3 albedo1 =
		SampleSrgb( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy * textureScale + float2( g_flTime * .02, g_flTime * .02 ) )
			.rgb;
	float3 albedo2 =
		SampleSrgb( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy * textureScale + float2( g_flTime * .02, g_flTime * .04 ) )
			.rgb;
	float fresnel = pow( max( -SparkViewVector( normalize( i.vNormalWs ) ).z, 0 ), 10 );
	float3 noise =
		SampleSrgb( g_tAlbedoMap, g_sWrap, ( i.vTextureCoords.xy * 8 + float2( 0, g_flTime * .03 ) ) * float2( 1, 0.5 ) )
			.rgb;
	float3 noise2 = SampleSrgb( g_tAlbedoMap, g_sWrap, ( i.vTextureCoords.xy * 12 + float2( 0, g_flTime * .2 ) ) ).rgb;
	float3 mask = SampleSrgb( g_tShaderMask, g_sWrap, i.vTextureCoords.xy * textureScale ).rgb;
	if ( i.vSparkPosition.z > 0.8 )
		mask *= 1;
	else if ( i.vSparkPosition.y < 0.5 )
	{
		mask *= clamp( i.vSparkPosition.y * 5, 0, 1 );
	}
	emission = bubbles * fresnel * noise2 * tint2 * mask;
	sparkAlbedo = ( albedo1 * noise + albedo2 ) * tint * mask;
	opacity = ( ( albedo1 + albedo2 ) * noise * 3 * mask ).r;
	sparkNormal = Noisenormal;
	sparkGloss = 100 * mask.r;
	clip( opacity - 0.5 );
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

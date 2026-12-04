// HEADER: Description = "NS2 exoscreen";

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
CreateInputTexture2D( SpecularMap, Linear, 8, "None", "_specularMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSpecularMap < Channel( RGBA, Box( SpecularMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( EmissiveMap, Linear, 8, "None", "_emissiveMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tEmissiveMap < Channel( RGBA, Box( EmissiveMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( BlendMap, Linear, 8, "None", "_blendMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tBlendMap < Channel( RGBA, Box( BlendMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( ExoMap, Linear, 8, "None", "_exoMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tExoMap < Channel( RGBA, Box( ExoMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( ScanlinesMap, Linear, 8, "None", "_scanlinesMap", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tScanlinesMap < Channel( RGBA, Box( ScanlinesMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
float g_flDissolveAmount < Default1( 0.0 ); >;
float g_flCloseAmount < Default1( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 emission = 0;
	float3 sparkAlbedo = 0;
	float3 sparkSpecular = 0;
	float sparkGloss = 0;
	float3 sparkNormal = float3( 0, 0, 1 );
	float opacity = 1;
	float f = 1 - g_flDissolveAmount;
	float blendcir3 = Tex2DS( g_tExoMap, g_sWrap, i.vTextureCoords.xy * float2( 1, 1 ) ).r;
	float blendcir =
		Tex2DS( g_tBlendMap, g_sWrap, i.vTextureCoords.xy * float2( 8, 8 ) + float2( g_flTime * .1, g_flTime * .25 ) ).r;
	float blendcir2 =
		Tex2DS( g_tBlendMap, g_sWrap, i.vTextureCoords.xy * float2( 0.05, 4 ) + float2( g_flTime * -.1, g_flTime * .15 ) )
			.r;
	float param = blendcir3 + ( blendcir * blendcir2 ) + 0.1;
	float textureSpeed = 2;
	float destroySpeed = 1;
	float4 specularGloss = Tex2DS( g_tSpecularMap, g_sWrap, i.vTextureCoords.xy );
	float3 albedo = Tex2DS( g_tAlbedoMap, g_sWrap, i.vTextureCoords.xy ).rgb;
	float3 emissive = SampleSrgb( g_tEmissiveMap, g_sWrap, i.vTextureCoords.xy ).rgb;
	float3 light = max( -SparkViewVector( normalize( i.vNormalWs ) ).z, 0 ) * 0.5;
	float3 specular =
		pow( saturate( dot( SparkViewVector( normalize( i.vNormalWs ) ), normalize( float3( 0, 1, -1 ) ) ) ), 100 ) *
		specularGloss.rgb;
	float closeFraction = pow( g_flCloseAmount, 4 );
	sparkAlbedo = albedo * ( 1 - closeFraction );
	sparkNormal = Ns2DecodeNormal( Tex2DS( g_tNormalMap, g_sWrap, i.vTextureCoords.xy ) );
	sparkSpecular = specularGloss.rgb * ( 1 - closeFraction );
	sparkGloss = specularGloss.a;
	opacity = 1 - pow( abs( param - 1 ), destroySpeed );
	float blend = pow( param, textureSpeed );
	emission = emissive + ( light * albedo + specular ) * closeFraction;
	if ( blend + f <= 1 )
	{
		emission +=
			3 *
			( ( 1 - ( blend + f ) ) *
			  Tex2DS( g_tScanlinesMap, g_sWrap, i.vTextureCoords.xy * float2( 1, 70 ) + float2( 0, g_flTime * -.75 ) ).rgb *
			  float3( 2.2, 4.2, 6 ) );
	}
	opacity = opacity + f - 0.5;
	if ( opacity < 0.5 )
	{
		opacity = 0.2;
		sparkAlbedo.rgb = 0;
		float4 scanlines =
			Tex2DS( g_tScanlinesMap, g_sWrap, i.vSparkPosition.xy * 50 + float2( g_flTime * .02, g_flTime * -.25 ) );
		emission = scanlines.rgb * scanlines.a * 0.1;
	}
	clip( opacity - 0.5 );
	return ShadeSparkSurface( i, sparkAlbedo, sparkSpecular, sparkGloss, sparkNormal, emission * opacity );
}
#endif

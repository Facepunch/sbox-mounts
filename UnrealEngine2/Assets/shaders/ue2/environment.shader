#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_UE2_BLEND, 0..7( 0="Overwrite", 1="Modulate", 2="Alpha", 3="Alpha Modulate", 4="Translucent", 5="Darken", 6="Brighten", 7="Invisible" ), "Blending" );
Feature( F_UE2_WRITE_DEPTH, 0..1, "Depth" );
Feature( F_UE2_ENV_MODE, 0..6( 0="Environment only", 1="Specular", 2="Diffuse alpha specular", 3="Masked specular", 4="Texture combiner", 5="Masked texture combiner", 6="Combiner specular" ), "Environment Map" );
Feature( F_UE2_OPACITY, 0..1, "Material Inputs" );
Feature( F_UE2_UV_MOTION, 0..2( 0="Off", 1="Rotate", 2="Oscillate" ), "Material Inputs" );
Feature( F_UE2_DIFFUSE_INPUT, 0..3( 0="Bitmap", 1="Animation", 2="Two layers", 3="Masked overlay" ), "Material Inputs" );
Feature( F_UE2_DETAIL, 0..1, "Material Inputs" );
Feature( F_UE2_CUBE, 0..1, "Environment Map" );

StaticCombo( S_UE2_OPACITY, F_UE2_OPACITY, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_UE2_DIFFUSE_INPUT, F_UE2_DIFFUSE_INPUT, Sys( ALL ) );
#define MATERIAL_CONTROLLED_BACKFACES 1
#define S_ALPHA_TEST 0
#define S_UV2_DEFAULT_FOR_AO 0
#if !S_MODE_DEPTH
#define S_UV2 1
#endif
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT {
	#include "sbox/standard_vertex_input.slangh"
	#if S_UE2_DIFFUSE_INPUT >= 2
		float4 vMeshColor : COLOR0 < Semantic( Color ); >;
	#endif
};
struct PS_INPUT {
	float2 vIlluminationUV : TEXCOORD19;
	#include "sbox/standard_pixel_input.slangh"
	#if S_UE2_OPACITY
		float2 vOpacityUV : TEXCOORD16;
	#endif
	float3 vReflection : TEXCOORD15;
	#if S_UE2_DIFFUSE_INPUT == 3
		float2 vOverlayUV : TEXCOORD20;
	#endif
	float2 vMaskUV : TEXCOORD18;
	#if S_UE2_DIFFUSE_INPUT >= 2
		float vMaskAlpha : TEXCOORD17;
	#endif
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"
#include "opacity.slangh"
#include "uv_motion.slangh"
bool g_bBitmapCoordinates < Default( 0 ); >;
float4 g_vSpecularUV < Default4( 1, 1, 0, 0 ); >;
float2 g_vSpecularScroll < Default2( 0, 0 ); >;
bool g_bUseDiffuseMaskUV < Default( 0 ); >;
bool g_bCameraSpace < Default( 1 ); >;

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	float2 opacityUV;
	float2 uv = i.vTexCoord;
	MaterialUVs( uv, i.vTexCoord, opacityUV );
	#if S_UE2_UV_MOTION
		float2 lightUV = i.vTexCoord;
		if ( g_bMoveIllumination ) i.vTexCoord = uv;
	#endif
	#if S_UE2_DIFFUSE_INPUT == 3
		float2 overlayUV = i.vTexCoord;
		i.vTexCoord = uv;
	#endif
	PS_INPUT o = VS_SharedStandardProcessing( i );
	#if S_UE2_DIFFUSE_INPUT == 3
		o.vOverlayUV = overlayUV;
	#endif
	o.vIlluminationUV = o.vTextureCoords.xy;
	#if S_UE2_UV_MOTION
		if ( g_bMoveIllumination ) o.vIlluminationUV = lightUV;
	#endif
	#if S_UE2_OPACITY
		o.vOpacityUV = OpacityUV( opacityUV );
	#endif
	o.vMaskUV = g_bUseDiffuseMaskUV ? o.vTextureCoords.xy : uv;
	if ( g_bBitmapCoordinates )
	{
		o.vReflection = float3( uv * g_vSpecularUV.xy + g_vSpecularUV.zw + g_flTime * g_vSpecularScroll, 0 );
	}
	else
	{
		float3 direction = reflect( normalize( o.vPositionWs - g_vCameraPositionWs ), normalize( o.vNormalWs ) );
		// The fixed-function texture stage generates a reflection vector at each vertex.
		if ( g_bCameraSpace )
		{
			float3 right = cross( g_vCameraDirWs, g_vCameraUpDirWs );
			o.vReflection = float3( dot( direction, right ), dot( direction, g_vCameraUpDirWs ), dot( direction, g_vCameraDirWs ) );
		}
		else
		{
			o.vReflection = direction * float3( 1, -1, 1 );
		}
	}
	#if S_UE2_DIFFUSE_INPUT >= 2
		o.vMaskAlpha = i.vMeshColor.a;
	#endif
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_UE2_ENV_MODE, F_UE2_ENV_MODE, Sys( ALL ) );
#include "blendstate.slangh"
#define COLOR_SAMPLER_DEFINED
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#include "sbox/standard_pixel_processing.slangh"
#if S_UE2_DIFFUSE_INPUT == 1
	#include "frames.slangh"
#endif
StaticCombo( S_UE2_DETAIL, F_UE2_DETAIL, Sys( ALL ) );
#if S_UE2_DETAIL
	#include "detail.slangh"
#endif
#include "opacity.slangh"
StaticCombo( S_UE2_CUBE, F_UE2_CUBE, Sys( ALL ) );
#if S_UE2_CUBE
	CreateInputTextureCube( EnvironmentCube, Srgb, 8, "", "_cube", "Environment Map", Default4( 1, 1, 1, 1 ) );
	TextureCube g_tEnvironmentCube < Channel( RGBA, Box( EnvironmentCube ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	SamplerState g_sCube < Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
#else
	CreateInputTexture2D( Environment, Srgb, 8, "", "_env", "Environment Map", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tEnvironment < Channel( RGBA, Box( Environment ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#endif
#if S_UE2_ENV_MODE >= 5 || S_UE2_DIFFUSE_INPUT == 3
	#include "layer_mask.slangh"
#endif
#include "combine_stage.slangh"
#include "lightmap.slangh"
#if S_UE2_ENV_MODE >= 1 && S_UE2_ENV_MODE <= 3
	#include "illumination.slangh"
	float3 g_vEnvironmentTint < Default3( 1, 1, 1 ); >;
	bool g_bVertexSpecular < Default( 0 ); >;
#endif
#if S_UE2_DIFFUSE_INPUT >= 2 && S_UE2_ENV_MODE < 4
	#if S_UE2_DIFFUSE_INPUT == 3
		#define S_UE2_COMBINER 7
	#else
		#define S_UE2_COMBINER 1
	#endif
	#include "combiner.slangh"
#elif S_UE2_ENV_MODE >= 4
	bool g_bReflectSecond < Default( 0 ); >;
	float g_flColorOperation < Default( 0 ); >;
	float g_flAlphaOperation < Default( 0 ); >;
	float g_flModulate < Default( 1 ); >;
	float g_flMaskSource < Default( 0 ); >;
	bool g_bInvertMask < Default( 0 ); >;
#endif
#if S_UE2_ENV_MODE == 6
	CreateInputTexture2D( BaseColor, Srgb, 8, "", "_base", "Diffuse", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tBaseColor < Channel( RGBA, Box( BaseColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#endif
#if S_UE2_ENV_MODE == 3 || S_UE2_ENV_MODE == 6
	CreateInputTexture2D( SpecularityMask, Linear, 8, "", "_specmask", "Specular", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tSpecularityMask < Channel( RGBA, Box( SpecularityMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
#endif
float g_flAlphaRef < Default( -1.0 ); >;

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	#if S_UE2_CUBE
		float4 env = g_tEnvironmentCube.Sample( g_sCube, i.vReflection );
	#else
		#if S_UE2_ENV_MODE >= 1 && S_UE2_ENV_MODE <= 3
			float4 env = g_bVertexSpecular ? i.vVertexColor : Tex2DS( g_tEnvironment, g_sAniso, i.vReflection.xy );
		#else
			float4 env = Tex2DS( g_tEnvironment, g_sAniso, i.vReflection.xy );
		#endif
	#endif
	#if S_UE2_ENV_MODE >= 1 && S_UE2_ENV_MODE <= 3
		if ( any( g_vEnvironmentTint != 1 ) )
			env.rgb = SrgbGammaToLinear( saturate( SrgbLinearToGamma( env.rgb ) * g_vEnvironmentTint ) );
	#endif
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	#if S_TRANSLUCENT
		surface.flOpacity *= g_flOpacityScale;
	#endif
	#if S_UE2_ENV_MODE
		#if S_UE2_DIFFUSE_INPUT == 1
			float4 diffuse = SampleFrame( g_sAniso, i.vTextureCoords.xy );
		#elif S_UE2_DIFFUSE_INPUT == 3 && S_UE2_ENV_MODE < 4
			float4 diffuse = CombineLayers( i.vTextureCoords.xy, i.vOverlayUV, i.vMaskAlpha.xxxx );
		#elif S_UE2_DIFFUSE_INPUT == 2 && S_UE2_ENV_MODE < 4
			float4 diffuse = CombineLayers( i.vTextureCoords.xy, i.vTextureCoords.xy, i.vMaskAlpha.xxxx );
		#else
			float4 diffuse = Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy );
		#endif
		#if S_UE2_DETAIL && S_UE2_ENV_MODE != 6
			diffuse = ApplyDetail( diffuse, i.vTextureCoords.xy );
		#endif
		#if S_UE2_ENV_MODE >= 4
			diffuse.rgb = SrgbLinearToGamma( diffuse.rgb );
			env.rgb = SrgbLinearToGamma( env.rgb );
			float4 a = g_bReflectSecond ? diffuse : env;
			float4 b = g_bReflectSecond ? env : diffuse;
			float mask = g_flMaskSource == 1 ? b.a : a.a;
			#if S_UE2_ENV_MODE == 5
				mask = LayerMask( i.vMaskUV );
			#elif S_UE2_ENV_MODE == 6
				// Only the RGB result contributes to specular lighting.
				if ( g_flColorOperation == 5 && g_flMaskSource == 3 )
					mask = LayerMask( i.vMaskUV );
			#endif
			diffuse = CombineStage( a, b, g_bInvertMask ? 1 - mask : mask, g_flColorOperation, g_flAlphaOperation, g_flModulate );
			diffuse.rgb = SrgbGammaToLinear( diffuse.rgb );
			#if S_UE2_ENV_MODE == 6
				env.rgb = diffuse.rgb * Tex2DS( g_tSpecularityMask, g_sAniso, i.vMaskUV ).a;
				diffuse = Tex2DS( g_tBaseColor, g_sAniso, i.vMaskUV );
				#if S_UE2_DETAIL
					diffuse = ApplyDetail( diffuse, i.vMaskUV );
				#endif
			#endif
		#elif S_UE2_ENV_MODE == 2
			env.rgb *= diffuse.a;
		#elif S_UE2_ENV_MODE == 3
			env.rgb *= Tex2DS( g_tSpecularityMask, g_sAniso, i.vMaskUV ).a;
		#endif
		surface = CalculateDiffuseAndSpecularFromAlbedoAndMetalness( surface, diffuse.rgb * i.vVertexColor.rgb, 0 );
		#if S_UE2_ENV_MODE < 4
			surface.vEmissive = env.rgb;
			ApplyIllumination( surface, diffuse, i.vIlluminationUV, i.vTextureCoords.xy );
		#elif S_UE2_ENV_MODE == 6
			surface.vEmissive = env.rgb;
		#endif
		#if S_UE2_OPACITY
			surface.flOpacity *= SampleOpacity( i.vOpacityUV );
		#else
			surface.flOpacity *= diffuse.a;
		#endif
		if ( surface.flOpacity <= g_flAlphaRef ) discard;
	#else
		surface = CalculateDiffuseAndSpecularFromAlbedoAndMetalness( surface, env.rgb * i.vVertexColor.rgb, 0 );
	#endif
	#if !S_MODE_DEPTH
		ApplyBspLightmap( surface, i.vTextureCoords.zw );
	#endif
	return PS_FinalCombiner( surface );
}

#endif // PS

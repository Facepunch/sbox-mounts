// HEADER: Description = "Serious Engine 3 model material";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Translucent" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#define S_UV2 1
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
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Material", Default3( 1, 1, 1 ) );
CreateInputTexture2D( TextureTranslucency, Linear, 8, "", "_trans", "Material", Default( 1 ) );
CreateInputTexture2D( TextureNormal, Linear, 8, "NormalizeNormals", "_normal", "Material", Default3( 0.5, 0.5, 1 ) );
CreateInputTexture2D( TextureTintMask, Linear, 8, "", "_tint", "Material", Default( 1 ) );
Texture2D g_tColor < Channel( RGB, AlphaWeighted( TextureColor, TextureTranslucency ), Srgb ); Channel( A, Box( TextureTranslucency ), Linear ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tNormal < Channel( RGB, Box( TextureNormal ), Linear ); Channel( A, Box( TextureTintMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
TextureAttribute( RepresentativeTexture, g_tColor );
TextureAttribute( LightSim_DiffuseAlbedoTexture, g_tColor );
BoolAttribute( SupportsMappingDimensions, true );
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );
BoolAttribute( DoNotCastShadows, F_DO_NOT_CAST_SHADOWS != 0 );

#define MATERIAL_ALPHA_TEXTURE g_tColor
#include "sbox/pixel.slangh"

SamplerState TextureFiltering < Filter( F_TEXTURE_FILTERING == 0 ? ANISOTROPIC : ( F_TEXTURE_FILTERING == 1 ? BILINEAR : ( F_TEXTURE_FILTERING == 2 ? TRILINEAR : ( F_TEXTURE_FILTERING == 3 ? POINT : NEAREST ) ) ) ); MaxAniso( 8 ); >;

float3 UnpackSe3Normal( float2 uv, float3 vNormalWs, float3 vTangentUWs, float3 vTangentVWs )
{
	float4 t = g_tNormal.Sample( TextureFiltering, uv );

	float3 vNormalTs;
	vNormalTs.x = t.r;
	vNormalTs.y = t.b > 0 ? t.a : t.g;
	vNormalTs.xy = vNormalTs.xy * 2.0 - 1.0;
	vNormalTs.y = -vNormalTs.y;
	vNormalTs.z = sqrt( saturate( 1.0 - dot( vNormalTs.xy, vNormalTs.xy ) ) );

	return TransformNormal( vNormalTs, vNormalWs, vTangentUWs, vTangentVWs );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init( i );

	float4 col = g_tColor.Sample( TextureFiltering, i.vTextureCoords.xy );
	m.Albedo = col.rgb;
	m.Opacity = col.a;

	m.Transmission = 0.0;
	m.Metalness = 0.0;
	m.AmbientOcclusion = 1.0;

	m.Normal = UnpackSe3Normal( i.vTextureCoords.zw, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.TextureCoords = i.vTextureCoords.xy;
	return ShadingModelStandard::Shade( i, m );
}
#endif

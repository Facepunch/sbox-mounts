// HEADER: Description = "Source 1 masked scrolling clouds";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_SOURCE_PROXIES, 0..1, "Source 1" );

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
#include "sbox/vertex.slangh"
#include "uv.hlsl"

float2 g_vCloudScale < Default2( 1, 1 ); >;
float2 g_vMaskScale < Default2( 1, 1 ); >;
float3 g_vSourceBaseTransformU < Default3( 1, 0, 0 ); >;
float3 g_vSourceBaseTransformV < Default3( 0, 1, 0 ); >;
float3 g_vSourceBaseScroll < Default3( 0, 0, 1 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vTextureCoords.xy = SourceUv( i.vTextureCoords.xy, g_vSourceBaseTransformU, g_vSourceBaseTransformV, g_vSourceBaseScroll, g_vSourceBaseProxyU, g_vSourceBaseProxyV ) * g_vCloudScale;
	i.vTextureCoords.zw = v.vTexCoord2 * g_vMaskScale;
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
#define BLEND_MODE_ALREADY_SET 1
#include "sbox/pixel.slangh"

RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
#if S_ADDITIVE_BLEND
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
#else
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif
BoolAttribute( DoNotCastShadows, true );
CreateInputTexture2D( Cloud, Srgb, 8, "None", "_color", "Source 1", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( Mask, Srgb, 8, "None", "_mask", "Source 1", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Cloud ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tMask < Channel( RGBA, Box( Mask ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 cloud = g_tColor.Sample( g_sAniso, i.vTextureCoords.xy ) * g_tMask.Sample( g_sAniso, i.vTextureCoords.zw );
	float3 world = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
	cloud.a *= 2 * smoothstep( 0.3, 0.6, Fog::Transmittance( world, i.vPositionSs.xy ) );
	return cloud;
}
#endif

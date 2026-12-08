// HEADER: Description = "Source 1 normal-mapped smoke particles";

#include "sbox/pass.slangh"
Mode( Forward );
#include "sbox/common_features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Transparency" );
#define CUSTOM_MATERIAL_INPUTS
#define S_TRANSLUCENT 1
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
	return FinalizeVertex( ProcessVertex( v ) );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#define BLEND_MODE_ALREADY_SET
#include "sbox/pixel.slangh"
BoolAttribute( DoNotCastShadows, true );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
CreateInputTexture2D( Billow, Linear, 8, "None", "_normal", "Source 1", Default4( 0.5, 0.5, 1, 1 ) );
Texture2D g_tBillow < Channel( RGBA, Box( Billow ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
TextureAttribute( RepresentativeTexture, g_tBillow );
float3 g_vSphereLightPosition < Default3( 0, 0, 0 ); >;
float3 g_vSphereLightColor < Default3( 1, 1, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 billow = g_tBillow.Sample( g_sAniso, i.vTextureCoords.xy );
	float3 position = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 toLight = g_vSphereLightPosition - position;
	float distanceSq = max( dot( toLight, toLight ), 0.0001 );
	float3 direction = toLight * rsqrt( distanceSq );
	float3 lightTs = float3( dot( direction, i.vTangentUWs ), dot( direction, i.vTangentVWs ), dot( direction, i.vNormalWs ) );
	float strength = max( 0.01, max( g_vSphereLightColor.x, max( g_vSphereLightColor.y, g_vSphereLightColor.z ) ) );
	float3 direct = (0.5 + dot( billow.rgb - 0.5, lightTs )) * g_vSphereLightColor / max( distanceSq, strength );
	return float4( i.vVertexColor.rgb + direct, i.vVertexColor.a * billow.a );
}
#endif

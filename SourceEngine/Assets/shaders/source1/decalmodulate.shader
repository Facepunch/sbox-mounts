// HEADER: Description = "Source 1 decal modulation";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Transparency" );
Feature( F_SOURCE_PROXIES, 0..1, "Source 1" );
Feature( F_SOURCE_TEXTURE_ANIMATION, 0..1, "Source 1" );

#define CUSTOM_MATERIAL_INPUTS
#define S_UNLIT 1
#define S_TRANSLUCENT 1
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	nointerpolation float flSourceFrame : TEXCOORD16;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
#include "uv.hlsl"

#include "frames.hlsl"

float3 g_vSourceBaseTransformU < Default3( 1, 0, 0 ); >;
float3 g_vSourceBaseTransformV < Default3( 0, 1, 0 ); >;
float3 g_vSourceBaseScroll < Default3( 0, 0, 1 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.flSourceFrame = SourceFrame();
	i.vTextureCoords.xy = SourceUv( i.vTextureCoords.xy, g_vSourceBaseTransformU, g_vSourceBaseTransformV, g_vSourceBaseScroll, g_vSourceBaseProxyU, g_vSourceBaseProxyV );
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#define DEPTH_STATE_ALREADY_SET
#define BLEND_MODE_ALREADY_SET
#include "sbox/pixel.slangh"
#include "frames.hlsl"

BoolAttribute( DoNotCastShadows, true );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, DEST_COLOR );
RenderState( DstBlend, SRC_COLOR );
RenderState( DepthBias, 250 );
RenderState( SlopeScaleDepthBias, 0.5 );
RenderState( DepthBiasClamp, 0.0005 );

// Preserve destination alpha; Source's optional depth-in-alpha is not used here.
RenderState( ColorWriteEnable0, RGB );

SamplerState g_sSourceWrap < Attribute( "g_tColorSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( SourceColor, Linear, 8, "None", "_color", "Source 1", Default4( 1, 1, 1, 1 ) );
#if S_SOURCE_TEXTURE_ANIMATION
	Texture2DArray g_tColor < Channel( RGBA, Box( SourceColor ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#else
	Texture2D g_tColor < Channel( RGBA, Box( SourceColor ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif
TextureAttribute( RepresentativeTexture, g_tColor );


[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 texel = g_tColor.Sample( g_sSourceWrap, SourceFrameUv( i.vTextureCoords.xy, i.flSourceFrame ) );
	if ( texel.a <= 0 ) discard;
	if ( g_bFogEnabled )
	{
		float3 world = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
		float visibility = Fog::ModulationTransmittance( world, i.vPositionSs.xy );
		texel.rgb = lerp( texel.rgb, 0.5, pow( saturate( 1 - visibility ), 0.4 ) );
	}
	return texel;
}
#endif

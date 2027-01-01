// HEADER: Description = "Left 4 Dead 2 Spitter goo";

#include "sbox/pass.slangh"

Mode( Forward );

#define S_TRANSLUCENT 1
#include "sbox/shared.slangh"

struct VertexInput
{
	float3 Position : POSITION < Semantic( PosXyz ); >;
	float2 UV : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
	float4 Color : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	float4 Position : SV_Position;
	float2 UV : TEXCOORD0;
	float4 Color : COLOR0;
	float2 World : TEXCOORD1;
	float4 Clip : TEXCOORD2;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i;
	i.Position = Position3WsToPs( v.Position );
	i.Clip = i.Position;
	i.UV = v.UV;
	i.Color = v.Color;
	i.World = v.Position.xy;
	return i;
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

Texture2D g_tScene < Attribute( "GooScene" ); SrgbRead( false ); >;
Texture2D g_tNormal < Attribute( "GooNormal" ); SrgbRead( false ); >;
Texture2D g_tNoise < Attribute( "GooNoise" ); SrgbRead( false ); >;
SamplerState g_sWrap < Filter( TRILINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;

// particle\warp_pool_01.vmt's $refractamount
static const float RefractAmount = 0.07625;

// refract_ps20b with $spitternoisetexture: the floor behind, bent and tinted, its green raised by noise and most of all in the dark
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 normal = g_tNormal.Sample( g_sWrap, i.UV );
	float2 screen = i.Clip.xy / i.Clip.w * float2( 0.5, -0.5 ) + 0.5;
	float2 bent = screen + (normal.xy * 2 - 1) * normal.a * RefractAmount * i.Color.a;
	float3 color = g_tScene.SampleLevel( g_sTrilinearClamp, saturate( bent ), 0 ).rgb * i.Color.rgb;
	float noise = g_tNoise.Sample( g_sWrap, i.World * 0.005 ).r * 3;
	float light = dot( color, 1.0 / 3 );
	color.g = color.g * max( 1, (4 - 3 * saturate( light * 50 )) * noise ) + noise * 0.0125 * (1 - saturate( light * 5 ));
	return float4( color, normal.a * i.Color.a );
}
#endif

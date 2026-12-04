#include "sbox/pass.slangh"
#include "sbox/post/shared.slangh"

Mode( Default );
Mode( Forward );

RenderState( DepthEnable, false );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );

Texture2D Frame < Attribute( "StunFrame" ); SrgbRead( false ); >;
float Blend < Attribute( "StunBlend" ); >;
float Offset < Attribute( "StunOffset" ); >;

struct VertexInput
{
	float3 position : POSITION < Semantic( PosXyz ); >;
	float2 uv : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float4 position : SV_Position;
	float2 uv : TEXCOORD0;
};

[shader( "vertex" )]
PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.position = float4( i.position.xy, 0, 1 );
	o.uv = float2( i.uv.x * (1 + Offset), i.uv.y );
	return o;
}

[shader( "pixel" )]
float4 MainPs( PixelInput i ) : SV_Target0
{
	return float4( Frame.SampleLevel( g_sTrilinearClamp, i.uv, 0 ).rgb, Blend );
}

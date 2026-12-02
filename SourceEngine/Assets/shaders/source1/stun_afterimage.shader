MODES
{
	Default();
	Forward();
}

COMMON
{
	#include "postprocess/shared.hlsl"
}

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

VS
{
	PixelInput MainVs( VertexInput i )
	{
		PixelInput o;
		o.position = float4( i.position.xy, 0, 1 );
		o.uv = i.uv;
		return o;
	}
}

PS
{
	#include "postprocess/common.hlsl"

	RenderState( DepthEnable, false );
	RenderState( DepthWriteEnable, false );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );

	Texture2D Frame < Attribute( "StunFrame" ); SrgbRead( false ); >;
	float Blend < Attribute( "StunBlend" ); >;
	float Offset < Attribute( "StunOffset" ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = float2( i.uv.x * (1 + Offset), i.uv.y );
		return float4( Frame.SampleLevel( g_sTrilinearClamp, uv, 0 ).rgb, Blend );
	}
}

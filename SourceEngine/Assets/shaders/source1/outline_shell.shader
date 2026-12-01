HEADER
{
	Description = "Source 1 model outline shell";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	Forward();
}

COMMON
{
	#define CUSTOM_MATERIAL_INPUTS
	#define S_TRANSLUCENT 1
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"
	float g_flSourceOutlineWidth < Default( 0.5 ); >;

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vPositionWs += normalize( i.vNormalWs ) * g_flSourceOutlineWidth;
		i.vPositionPs = Position3WsToPs( i.vPositionWs );
		return FinalizeVertex( i );
	}
}

PS
{
	#define BLEND_MODE_ALREADY_SET
	#define DEPTH_STATE_ALREADY_SET
	#define CULL_MODE_ALREADY_SET
	#include "common/pixel.hlsl"

	BoolAttribute( DoNotCastShadows, true );
	RenderState( CullMode, FRONT );
	RenderState( DepthEnable, true );
	RenderState( DepthWriteEnable, false );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );

	float3 g_vSourceOutlineColor < Default3( 1, 1, 1 ); >;
	float g_flSourceOutlineAlpha < Default( 1 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		return float4( g_vSourceOutlineColor, g_flSourceOutlineAlpha );
	}
}

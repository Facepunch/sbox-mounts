#define S_UV2 1
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#include "common/shared.hlsl"

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vEyePositionAndIndex : TEXCOORD2 < Semantic( None ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

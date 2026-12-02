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
	#if S_SOURCE_EYE_REFRACT
		nointerpolation float4 vEyeCenterScale : TEXCOORD15;
		nointerpolation float3 vEyeWorldU : TEXCOORD16;
		nointerpolation float3 vEyeWorldV : TEXCOORD17;
	#endif
};

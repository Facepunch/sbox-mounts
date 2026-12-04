#define S_UV2 1
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vEyePositionAndIndex : TEXCOORD2 < Semantic( None ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	#if S_SOURCE_EYE_REFRACT
		nointerpolation float4 vEyeCenterScale : TEXCOORD15;
		nointerpolation float3 vEyeWorldU : TEXCOORD16;
		nointerpolation float3 vEyeWorldV : TEXCOORD17;
	#endif
};

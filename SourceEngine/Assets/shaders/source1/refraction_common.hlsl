#define S_TRANSLUCENT 1
#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"

#ifndef S_SOURCE_SCREENSPACE
	#define S_SOURCE_SCREENSPACE 0
#endif

struct VertexInput
{
	#if S_SOURCE_SCREENSPACE
		float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	#else
	#include "sbox/common_vertex_input.slangh"
	float4 vSourceColor : COLOR0 < Semantic( Color ); >;
	#endif
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vSourceColor : COLOR0;
	nointerpolation float flSourceAlpha : TEXCOORD15;
	nointerpolation float flSourceFrame : TEXCOORD16;
	nointerpolation float3 vSourceOriginWs : TEXCOORD17;
};

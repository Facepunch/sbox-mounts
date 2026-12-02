HEADER
{
	Description = "VertexLitGeneric with cloak";
}

FEATURES
{
	#include "source1/generic_features.hlsl"
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	#define S_SOURCE_CLOAK 1
	#define S_SOURCE_VORTWARP 0
	#define S_SOURCE_TRANSITION 0
	#define S_SOURCE_UNLIT 0
	#include "source1/generic_common.hlsl"
}

VS
{
	#include "source1/generic_vs.hlsl"
}

PS
{
	#define S_SOURCE_MODEL_LIGHTING 1
	#include "source1/generic_ps.hlsl"
}

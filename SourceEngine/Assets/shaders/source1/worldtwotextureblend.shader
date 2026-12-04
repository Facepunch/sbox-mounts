// HEADER: Description = "WorldTwoTextureBlend";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );
#include "generic_features.hlsl"

#define S_SOURCE_VORTWARP 0
#define S_SOURCE_TRANSITION 0
#define S_SOURCE_UNLIT 0
#define S_SOURCE_WORLD_TWO_TEXTURE 1
#include "generic_common.hlsl"

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "generic_vs.hlsl"
[shader( "vertex" )] PixelInput MainVs( VertexInput v ) { return SourceGenericVs( v ); }
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "generic_ps.hlsl"
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0 { return SourceGenericPs( i ); }
#endif

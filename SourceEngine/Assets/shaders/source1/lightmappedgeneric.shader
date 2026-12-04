// HEADER: Description = "LightmappedGeneric";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );
#include "generic_features.hlsl"
Feature( F_SOURCE_DECAL, 0..1, "Source 1" );

#define S_SOURCE_VORTWARP 0
#define S_SOURCE_TRANSITION 0
#define S_SOURCE_UNLIT 0
#include "generic_common.hlsl"

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "generic_vs.hlsl"
[shader( "vertex" )] PixelInput MainVs( VertexInput v ) { return SourceGenericVs( v ); }
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( DepthBias, F_SOURCE_DECAL ? 250 : 0 );
RenderState( SlopeScaleDepthBias, F_SOURCE_DECAL ? 0.5 : 0 );
RenderState( DepthBiasClamp, F_SOURCE_DECAL ? 0.0005 : 0 );
#include "generic_ps.hlsl"
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0 { return SourceGenericPs( i ); }
#endif

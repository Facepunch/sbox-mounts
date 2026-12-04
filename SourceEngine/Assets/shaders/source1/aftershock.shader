// HEADER: Description = "aftershock";

#include "sbox/pass.slangh"

Mode( Forward );
#include "refraction_features.hlsl"

#define S_SOURCE_CORE 0
#define S_SOURCE_AFTERSHOCK 1
#include "refraction_common.hlsl"

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "refraction_vs.hlsl"
[shader( "vertex" )] PixelInput MainVs( VertexInput v ) { return SourceRefractionVs( v ); }
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "refraction_ps.hlsl"
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0 { return SourceRefractionPs( i ); }
#endif

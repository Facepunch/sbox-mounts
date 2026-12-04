// HEADER: Description = "Source 1 underwater overlay";

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );
#include "refraction_features.hlsl"

#define S_SOURCE_SCREENSPACE 1
#define S_SOURCE_CORE 0
#define S_SOURCE_AFTERSHOCK 0
#include "refraction_common.hlsl"

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "refraction_vs.hlsl"
[shader( "vertex" )] PixelInput MainVs( VertexInput v ) { return SourceRefractionVs( v ); }
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "refraction_ps.hlsl"
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0 { return SourceRefractionPs( i ); }
#endif

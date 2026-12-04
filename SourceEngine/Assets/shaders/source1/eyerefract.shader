// HEADER: Description = "eyerefract";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "eye_features.hlsl"

#define S_SOURCE_EYE_REFRACT 1
#include "eye_common.hlsl"

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "eye_vs.hlsl"
[shader( "vertex" )] PixelInput MainVs( VertexInput v ) { return SourceEyeVs( v ); }
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "eye_ps.hlsl"
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0 { return SourceEyePs( i ); }
#endif

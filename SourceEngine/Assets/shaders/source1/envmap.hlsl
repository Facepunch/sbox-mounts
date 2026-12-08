#ifndef SOURCE1_ENVMAP_HLSL
#define SOURCE1_ENVMAP_HLSL

float3 SourceBoundEnvmap( float3 radiance )
{
	radiance = max( radiance, 0 );
	float peak = max( radiance.r, max( radiance.g, radiance.b ) );
	return radiance / max( 1, peak );
}

#endif

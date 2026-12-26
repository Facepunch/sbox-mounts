#ifndef R2_HEIGHT_FOG_HLSL
#define R2_HEIGHT_FOG_HLSL

// Retail FogUnion piecewise height density and directional sun-cone inscattering (unbound = neutral).
cbuffer R2HeightFogConstants
{
	float4 g_vR2FogDensity;      // bottomDensity, topDensity, top-bottom, opacity
	float4 g_vR2FogColor;        // rgb, -distOffset
	float4 g_vR2FogDirectional;  // rgb, cos(halfAngle)
	float4 g_vR2FogDirection;    // xyz (toward sun), 1 / (1 - cos(halfAngle))
	float4 g_vR2FogHeight;       // zBottom, zTop, 1 / (zTop - zBottom), 0
};

float4 R2ComputeHeightFog( float3 position, float3 cameraPosition )
{
	if ( g_vR2FogDensity.w <= 0.0 )
		return float4( 0.0, 0.0, 0.0, 0.0 );
	float3 delta = position - cameraPosition;
	float distanceToCamera = length( delta );
	float3 direction = delta / max( distanceToCamera, 0.00001 );
	float cone = saturate( ( dot( g_vR2FogDirection.xyz, direction ) - g_vR2FogDirectional.w ) * g_vR2FogDirection.w );
	float3 color = g_vR2FogColor.rgb + g_vR2FogDirectional.rgb * ( cone * cone );
	float distanceInFog = max( distanceToCamera + g_vR2FogColor.w, 0.00001 );
	float low = min( position.z, cameraPosition.z );
	float high = max( position.z, cameraPosition.z );
	float heightDelta = high - low;
	float inverseDelta = rcp( max( heightDelta, 0.00001 ) );
	float startDensity = g_vR2FogDensity.x + g_vR2FogDensity.z * saturate( ( low - g_vR2FogHeight.x ) * g_vR2FogHeight.z );
	float endDensity = g_vR2FogDensity.x + g_vR2FogDensity.z * saturate( ( high - g_vR2FogHeight.x ) * g_vR2FogHeight.z );
	float2 fractions = saturate( ( g_vR2FogHeight.xy - low ) * inverseDelta );
	float bottomLength = distanceInFog * fractions.x;
	float transitionLength = distanceInFog * fractions.y - bottomLength;
	float topLength = distanceInFog * ( 1.0 - fractions.y );
	float opticalDepth = g_vR2FogDensity.x * bottomLength + g_vR2FogDensity.y * topLength
		+ ( startDensity + endDensity ) * 0.5 * transitionLength;
	return float4( color, ( 1.0 - exp2( -max( opticalDepth, 0.0 ) ) ) * g_vR2FogDensity.w );
}

float3 R2ApplyHeightFog( float3 color, float3 position, float3 cameraPosition, bool additive = false )
{
	float4 fog = R2ComputeHeightFog( position, cameraPosition );
	return lerp( color, additive ? float3( 0.0, 0.0, 0.0 ) : fog.rgb, fog.a );
}

#if !defined( SBOX_SHADER_API )
float3 R2ApplyHeightFog( float3 color, float3 position, bool additive = false )
{
	return R2ApplyHeightFog( color, position, g_vCameraPositionWs, additive );
}
#endif

#endif

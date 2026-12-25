#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#define S_TRANSLUCENT 1
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	return FinalizeVertex( ProcessVertex( v ) );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
#include "sbox/classes/light.slangh"
BoolAttribute( translucent, true );
BoolAttribute( NeedsLightProbe, true );
RenderState( CullMode, FRONT );
#if S_MODE_DEPTH
RenderState( DepthEnable, true );
RenderState( DepthWriteEnable, true );
RenderState( BlendEnable, false );
#else
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthEnable, false );
RenderState( DepthWriteEnable, false );
#endif

Texture3D g_tDensity < Attribute( "SmokeDensity" ); SrgbRead( false ); >;
float4 g_vCloud < Attribute( "SmokeBounds" ); >;
float3 g_vCenter < Attribute( "SmokeCenter" ); >;
float3 g_vExtent < Attribute( "SmokeExtent" ); >;
float3 g_vSmokeTime < Attribute( "SmokeTime" ); >; // age, growth, fade

// Material inputs from smoke_volume.vmat.
Texture3D g_tSmokeNoiseTex < SrgbRead( false ); >;
float3 g_vSmokeColor;
// The mounted grenade uses smoke_grenade_t_color in unteamed play.
static const float3 SmokeTint = float3( 180, 129, 50 ) / 255.0;
float g_flRayStepLength;
float g_flNoiseScaleLow;
float g_flNoiseScaleHigh;
float g_flNoiseSpeed;
float g_flNoiseOffset;
float g_flBoilStrength;
float g_flAOEffectDistance;
float g_flAOEffectStrength;
float g_flNoiseStrengthLow;
float g_flNoiseStrengthHigh;
float g_flSmokeNoiseStrength;
float g_flInteriorDarkening;
float g_flAmbientStrength;
float g_flVolumeNormalBlend;
float g_flNoiseNormalStrengthDirect;
float g_flDirectStrength;
float g_flDensity;
float g_flRimLightStrength;
float g_flNoiseMin;
float g_flNoiseMax;
float g_flNoisePower;
int g_nShadowInterpolateRaySteps;
int g_bExtraSample;

// Keep the coarse field authoritative for walls, bullet paths and blast cavities.
float Density( float3 pos )
{
	float base = g_tDensity.SampleLevel( g_sTrilinearClamp, pos, 0 ).r;
	// During dissipation, thin edges clear first while denser pockets linger.
	float fade = 1 - g_vSmokeTime.z;
	base -= 0.6 * fade * fade * fade;
	if ( base <= 0 ) return 0;

	// The broad billows roll across the rising fine detail. Drift rates are
	// fitted to CS2 playback in noise texture coordinates per second.
	float time = g_vSmokeTime.x * g_flNoiseSpeed;
	float3 flow = float3( 0.015, 0.03, -0.005 ) * time;
	float3 rise = float3( -0.005, -0.0025, -0.0225 ) * time;
	float low = g_tSmokeNoiseTex.SampleLevel( g_sTrilinearWrap, pos * g_flNoiseScaleLow * 0.5 + flow, 0 ).r;
	float high = g_tSmokeNoiseTex.SampleLevel( g_sTrilinearWrap, pos * g_flNoiseScaleHigh * 0.5 + rise + low * g_flBoilStrength, 0 ).r;
	float noise = sqrt( low ) * g_flNoiseStrengthLow + sqrt( high ) * g_flNoiseStrengthHigh;
	noise = pow( clamp( noise * 4, g_flNoiseMin, g_flNoiseMax ), g_flNoisePower ) + g_flNoiseOffset;
	float erosion = noise * g_flSmokeNoiseStrength;
	// Expand from the grenade into the voxel field. Use CS2's cl_smoke
	// torus radii, origin height and feather distance in world units.
	if ( g_vSmokeTime.y < 1 )
	{
		float3 offset = (pos - 0.5) * g_vCloud.w;
		// The initial ring reaches its full radius about one second after detonation.
		float growth = g_vSmokeTime.y * 1.5;
		offset.xy /= 1 + 0.5 * smoothstep( 0.0, 0.65, growth );
		float spread = smoothstep( 0.0, 1.0, growth );
		float2 ring = float2( length( offset.xy ), offset.z ) - float2( 61, 68 ) * spread;
		// The lower edge of the ring rolls out along the ground.
		ring.y = max( ring.y, ring.y * 0.5 );
		float radius = 88 * spread + g_vCloud.w * pow( saturate( growth - 1 ), 2 );
		base *= saturate( (radius - length( ring )) / 21 + erosion );
	}
	return saturate( base + erosion * min( 1 - base, 0.65 * sqrt( base ) ) ) * 1.4;
}

// Distance to the front of the volume along the view or shadow ray.
float Chord( float3 exitPoint, float3 ray )
{
	float3 span = (g_vExtent + sign( ray ) * (exitPoint - g_vCenter)) / max( abs( ray ), 1e-6 );
	return min( span.x, min( span.y, span.z ) );
}

// The light field varies more slowly than opacity. Interpolate it across ray steps.
float2 Lighting( float3 pos, float3 sun, float radius, float extinction )
{
	float above = Density( pos + float3( 0, 0, radius ) );
	float shadow = Density( pos + sun * radius ) + Density( pos + sun * radius * 2 )
		+ Density( pos + sun * radius * 4 );
	return exp( -extinction * float2( above * 4, shadow * 8 ) );
}

struct SmokeOutput
{
#if S_MODE_DEPTH
	float depth : SV_Depth;
#else
	float4 color : SV_Target0;
#endif
};

[shader( "pixel" )] SmokeOutput MainPs( PixelInput i )
{
	SmokeOutput result;
	if ( g_vSmokeTime.y <= 0 || g_vSmokeTime.z <= 0 ) discard;
#if S_MODE_DEPTH
	// Start at the light-facing edge. Only the dense part of the cloud casts a shadow.
	float3 exitPoint = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 ray = g_matViewToProjection[3].w != 0 ? g_vCameraDirWs : normalize( exitPoint - g_vCameraPositionWs );
	float stepSize = max( g_flRayStepLength, 1.0 );
	float opticalDepth = 0;
	[loop] for ( float t = Chord( exitPoint, ray ) - stepSize * 0.5; t > 0; t -= stepSize )
	{
		float3 point = exitPoint - t * ray;
		opticalDepth += Density( (point - g_vCloud.xyz) / g_vCloud.w + 0.5 ) * stepSize * g_vSmokeTime.z * g_flDensity;
		if ( opticalDepth >= g_flRayStepLength )
		{
			float4 projected = Position3WsToPs( point );
			result.depth = projected.z / projected.w;
			return result;
		}
	}
	discard;
	result.depth = 0;
#else
	// Draw the far side of the box, including when the eye is inside it. Opaque
	// depth clips the integration interval rather than discarding the whole ray.
	float3 eye = g_vCameraPositionWs;
	float3 exitPoint = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 ray = normalize( exitPoint - eye );
	float3 local = eye - g_vCloud.xyz;
	float start = max( 0.0, length( exitPoint - eye ) - Chord( exitPoint, ray ) );
	float3 scene = Depth::GetWorldPosition( i.vPositionSs.xy );
	float end = min( length( exitPoint - eye ), length( scene - eye ) );
	if ( end <= start ) discard;

	float stepSize = max( 1.0, g_flRayStepLength / (1 + g_bExtraSample) );
	float3 pos = (local + (start + 0.5 * stepSize) * ray) / g_vCloud.w + 0.5;
	float3 delta = ray * (stepSize / g_vCloud.w);
	float3 sun = -g_DirectionalLightDirection.xyz;
	float radius = g_flAOEffectDistance / g_vCloud.w;
	float transmittance = 1;
	float ambient = 0, direct = 0, distance = 0;
	float extinction = g_flAOEffectDistance * g_flAOEffectStrength * g_vSmokeTime.z;
	int stride = max( 1, g_nShadowInterpolateRaySteps );
	int remaining = -1;
	float2 lighting = 0, slope = 0;

	[loop] for ( float t = start; t < end && transmittance > 0.001; t += stepSize, pos += delta )
	{
		float density = Density( pos );
		if ( density <= 0 )
		{
			remaining = -1;
			continue;
		}

		if ( remaining <= 0 )
		{
			if ( remaining < 0 ) lighting = Lighting( pos, sun, radius, extinction );
			float2 next = Lighting( pos + delta * stride, sun, radius, extinction );
			slope = (next - lighting) / stride;
			remaining = stride;
		}

		float alpha = 1 - exp( -density * g_vSmokeTime.z * g_flDensity * min( stepSize, end - t ) );
		float weight = transmittance * alpha;
		ambient += weight * lighting.x * (1 - g_flInteriorDarkening * density);
		direct += weight * lighting.y * (g_flDirectStrength * lighting.x + density);
		lighting += slope;
		remaining--;
		distance += weight * (t + 0.5 * stepSize);
		transmittance *= 1 - alpha;
	}

	float opacity = 1 - transmittance;
	if ( opacity <= 0.001 ) discard;

	// Weight the probe position by the light scattered towards the eye.
	float3 point = eye + ray * (distance / opacity);
	float3 indirect = lerp( 0.5, AmbientLightColor.rgb, AmbientLightColor.a );
	float baked = 1;
	if ( ProbeLight::UsesProbes() )
	{
		float3 cube[6];
		SampleLightProbeVolume( cube, point );
		indirect = (cube[0] + cube[1] + cube[2] + cube[3] + cube[4] + cube[5]) / 6;
		// Use the density gradient at the scattering point to weight the probe faces.
		float3 uv = (point - g_vCloud.xyz) / g_vCloud.w + 0.5;
		float3 gradient = 0;
		[unroll] for ( int axis = 0; axis < 3; axis++ )
		{
			float3 offset = 0;
			offset[axis] = radius;
			gradient[axis] = g_tDensity.SampleLevel( g_sTrilinearClamp, uv - offset, 0 ).r
				- g_tDensity.SampleLevel( g_sTrilinearClamp, uv + offset, 0 ).r;
		}
		float magnitude = length( gradient );
		if ( magnitude > 0.001 )
		{
			float3 normal = gradient / magnitude;
			indirect = lerp( indirect, SampleIrradiance( cube, normal ), g_flVolumeNormalBlend );
			direct *= lerp( 1.0, saturate( dot( normal, sun ) ), g_flNoiseNormalStrengthDirect );
		}
		if ( PrimarySunIndexed() ) baked = ProbeLight::Sample( point, 0 ).Strength;
	}
	// In CS2 playback the team tint dissipates well before the smoke does.
	float3 tint = lerp( SmokeTint, 0.5, saturate( (g_vSmokeTime.x - 5) / 10 ) );
	float3 color = g_flAmbientStrength * ambient * indirect;
	if ( g_DirectionalLightEnabled )
	{
		// Test incoming light at the volume boundary. Lighting() already
		// integrates extinction from there, including the cloud's own shadow.
		float3 entry = point + sun * Chord( point, -sun );
		float visibility = DirectionalLightShadow::GetVisibility( entry, sun, i.vPositionSs );
		float rim = g_flRimLightStrength * saturate( dot( sun, ray ) );
		color += g_DirectionalLightColor.rgb * visibility * baked * direct * (g_flDirectStrength + rim);
	}
	result.color = float4( g_vSmokeColor * lerp( 1.0, tint, 0.7 ) * color / opacity, opacity );
#endif
	return result;
}
#endif

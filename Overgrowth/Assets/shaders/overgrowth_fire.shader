// HEADER: Description = "Overgrowth character flame ribbon";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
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
#define S_UV2 1
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	return FinalizeVertex( ProcessVertex( v ) );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
#include "sbox/procedural.slangh"
BoolAttribute( translucent, true );
RenderState( CullMode, NONE );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );

float FlameHash( float2 p )
{
	return 2.0 * FuzzyNoise( p, float2( 127.1, 311.7 ) ) - 1.0;
}
float FlameNoise( float2 p )
{
	float2 i = floor( p ), f = frac( p );
	float2 u = smoothstep( 0, 1, f );
	return lerp( lerp( FlameHash(i), FlameHash(i+float2(1,0)), u.x ),
		lerp( FlameHash(i+float2(0,1)), FlameHash(i+1), u.x ), u.y );
}
float Fractal( float2 p )
{
	p = frac( p / 100 + 0.5 ) * 100;
	float sum = 0, weight = 0.5;
	[unroll] for ( int i = 0; i < 6; i++ )
	{
		sum += (i == 5 ? 0.016625 : weight) * FlameNoise( p );
		p = float2( 1.6*p.x - 1.2*p.y, 1.2*p.x + 1.6*p.y );
		weight *= 0.5;
	}
	return sum;
}
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 world = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 ray = CalculateCameraToPositionDirWs( world );
	float heat = max( 0, i.vTextureCoords.x ), u = i.vTextureCoords.y - 0.5;
	float born = i.vTextureCoords.z, now = i.vTextureCoords.w;
	float2 p = float2( u + ray.y*0.2, (born + ray.x*0.02)*10 );
	float noise = Fractal(p);
	p.y += now*3;
	float noise2 = (Fractal(p*3) + Fractal(p*-2))*0.5;
	u += noise*0.3 + noise2*0.3 + 0.15;
	float width = min( pow(heat,0.6), 1 ) * 0.25;
	float alpha = abs(u) > width
		? pow( saturate(1-abs(u)+width), 60 ) * saturate((i.vTextureCoords.x+0.02)*10)
		: max( pow(abs(u)/max(width,0.00001),2), saturate((0.1-heat)*10) ) + pow( abs(0.5-abs(noise2)), 2 )*8;
	float depth = dot( world-g_vCameraPositionWs, g_vCameraDirWs ) / 40;
	float3 behind = Depth::GetWorldPosition( i.vPositionSs.xy );
	float soft = saturate( dot( behind-world, g_vCameraDirWs ) * (3.0/40) );
	float age = now-born;
	float fade = saturate((age-0.1)*20) * (1-saturate((age-0.3)*20)) * soft;
	alpha = max(0,alpha*0.25 + fade-1) * saturate(depth-0.4) * sqrt(heat);
	float3 normal = normalize( cross(ddx(world),ddy(world)) );
	alpha *= saturate( (abs(dot(normal,ray))-0.4)*2 );
	return float4(6-heat,sqrt(heat)*3,max(0,(heat*2.5)*(heat*2.5)-1)*0.5,alpha);
}
#endif

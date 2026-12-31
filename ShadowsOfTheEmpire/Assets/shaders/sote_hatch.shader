#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/shared.slangh"
#define CUSTOM_MATERIAL_INPUTS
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
RenderState( CullMode, NONE );
float4 g_vHatch < Attribute( "Hatch" ); Default4( 0, 0, 1, 0 ); >;
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	// Intersect the view ray with the four virtual walls below the deck.
	float3 ws = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 ray = ws - g_vCameraPositionWs;
	float2 x = g_vHatch.zw;
	float2 y = float2(-x.y,x.x);
	float2 d = ws.xy - g_vHatch.xy;
	float2 p = float2(dot(d,x),dot(d,y)) / 372.0;
	float2 v = float2(dot(ray.xy,x),dot(ray.xy,y)) / max(abs(ray.z),0.001);
	float2 t = (1.0 - sign(v)*p) / max(abs(v),0.0001);
	float depth = max(0.0,min(t.x,t.y));
	float2 wall = p + v * depth;
	float along = t.x < t.y ? wall.y : wall.x;
	float seam = abs(frac(along*4.0)-0.5);
	float rib = smoothstep(0.39,0.48,abs(frac(depth*3.0)-0.5));
	float light = exp(-depth*2.7) * (0.36 + rib*0.46 - smoothstep(0.45,0.48,seam)*0.20);
	float3 tint = float3(0.18,0.22,0.27)*light;
	tint += float3(0.65,0.12,0.025)*step(seam,0.08)*step(abs(frac(depth*3.0)-0.78),0.025)*exp(-depth*2);
	return float4(tint + 0.001,1);
}
#endif

// HEADER: Description = "Descent ENDLEVEL terrain, satellite and stars";
#include "sbox/pass.slangh"
Mode( Forward );
Mode( Default );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/system.slangh"
#include "sbox/view.slangh"
#include "sbox/math.slangh"
#include "sbox/instancing.slangh"
struct Input
{
 float3 position : POSITION < Semantic( PosXyz ); >;
 float4 uv : TEXCOORD0 < Semantic( uvw ); >;
 uint instance : TEXCOORD13 < Semantic( InstanceTransformUv ); >;
};
struct Fragment
{
 float4 position : SV_Position;
 noperspective float3 uv : TEXCOORD0;
 float3 local : TEXCOORD1;
 nointerpolation float3 eye : TEXCOORD2;
};
float3 g_vPortal < Default3(0,0,0); >;
float3 g_vForward < Default3(0,0,0); >;
float3 g_vRight < Default3(0,0,0); >;
float2 g_vHalfExtent < Default2(0,0); >;

float g_flKind < Default( 0 ); >;
Texture2D g_tIndices < SrgbRead( false ); >;
Texture2D g_tFade < SrgbRead( false ); >;
[shader("vertex")] Fragment MainVs(Input i)
{
 Fragment o;
 float3x4 transform=GetTransformMatrix(i.instance);
 float3 world=mul(transform,float4(i.position,1));
 if(g_flKind>1.5 && g_flKind<2.5) world=g_vCameraPositionWs.xyz+mul(transform,float4(i.position,0));
 o.position=Position3WsToPs(world);
 if(g_flKind>1.5 && g_flKind<2.5) o.position.xy+=i.uv.xy*o.position.w/float2(320,200);
 o.uv=i.uv.xyz;
 o.local=i.position-g_vPortal;
 float3 axis=mul(transform,float4(1,0,0,0));
 float3 delta=g_vCameraPositionWs.xyz-mul(transform,float4(g_vPortal,1));
 o.eye=mul(delta,(float3x3)transform)/max(0.000001,dot(axis,axis));
 return o;
}
[shader("pixel")] float4 MainPs(Fragment i) : SV_Target0
{
 // TERRAIN.C draws the mine into the central opening over the terrain.
 if (g_flKind<0.5 && dot(i.local,g_vForward)<0)
 {
  // Cut only the portion behind the opening as seen by this camera.
  float d=dot(i.eye,g_vForward);
  float3 p=d>0 ? lerp(i.eye,i.local,d/dot(i.eye-i.local,g_vForward)) : i.local;
  if (all(abs(float2(dot(p,g_vRight),dot(p,cross(g_vForward,g_vRight))))<g_vHalfExtent)) discard;
 }
 float3 c;
 if (g_flKind>1.5) c=i.uv.zzz;
 else
 {
  int index=int(round(g_tIndices.Load(int3(int2(frac(i.uv.xy)*64),0)).r*255));
  if(index==255) discard;
  int row=g_flKind>0.5 ? 32 : min(31,int(saturate(i.uv.z)*32));
  c=g_tFade.Load(int3(index,row,0)).rgb;
 }
 return float4(lerp(c/12.92,pow((c+0.055)/1.055,2.4),step(0.04045,c)),1);
}

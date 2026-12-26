// HEADER: Description = "Descent indexed mine surfaces";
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
 float3 normal : NORMAL < Semantic( Normal ); >;
 float4 uvl : TEXCOORD0 < Semantic( uvw ); >;
 float triangle : TEXCOORD1 < Semantic( uvw ); >;
 uint instance : TEXCOORD13 < Semantic( InstanceTransformUv ); >;
};
struct Fragment
{
 float4 position : SV_Position;
 float2 uv : TEXCOORD0;
 noperspective float light : TEXCOORD1;
 nointerpolation int polygon : TEXCOORD3;
};

float g_flFlash < Default( 1.0 ); >;
Texture2D g_tDynamic < SrgbRead( false ); >;
Texture2D g_tFaces < SrgbRead( false ); >;
float4 FaceData(int k)
{
 return g_tFaces.Load(int3(k & 255,k >> 8,0));
}
float g_flUnitScale < Default( 10.0 ); >;

[shader("vertex")] Fragment MainVs(Input i)
{
 Fragment o;
 float3x4 model = GetTransformMatrix(i.instance);
 float3 world = mul(model,float4(i.position,1));
 float3 normal = normalize(mul(model,float4(i.normal,0)));
 o.position = Position3WsToPs(world);
 o.uv = i.uvl.xy;
 // LIGHTING.C, default non-VR viewer. MAX_DIST is 64 but MAX_DIST_LOG is 5.
 // SETUP.ASM and MATRIX.ASM scale the full-window view before computing distance.
 float3 d = world-g_vCameraPositionWs.xyz;
 float3 f = g_vCameraDirWs.xyz, up = g_vCameraUpDirWs.xyz;
 float2 projection = abs(float2(g_matViewToProjection[0][0],g_matViewToProjection[1][1]));
 float3 scale = float3(projection,1.0)/max(1.0,max(projection.x,projection.y));
 float3 view = float3(dot(d,cross(f,up)),dot(d,up),dot(d,f))*scale;
 int tri = int(i.triangle);
 o.polygon = int(FaceData(tri >> 2)[tri & 3]);
 float3 v = floor(abs(view)*(65536.0/g_flUnitScale));
 float hi = max(v.x,max(v.y,v.z)), lo = min(v.x,min(v.y,v.z));
 float tail = floor((v.x+v.y+v.z-hi-lo)/4.0)+floor(lo/8.0);
 float dist = hi+tail+floor(tail/2.0);
 float falloff = max(0.0,floor((4194304.0-dist)/32.0));
 float face = max(0.0,-dot(normal,g_vCameraDirWs.xyz));
 float head = floor(falloff*(16384.0+floor(face*16384.0))/131072.0);
 int vertex = int(i.uvl.w);
 float dynamicLight = g_tDynamic.Load(int3(vertex & 255,vertex >> 8,0)).r;
 o.light = saturate((floor(i.uvl.z*g_flFlash*65536.0)+head+dynamicLight)/65536.0);
 return o;
}

Texture2D g_tIndices < SrgbRead( false ); >;
Texture2D g_tFade < SrgbRead( false ); >;
float g_flWhite < Default( 0.0 ); >;
float g_flUnlit < Default( 0.0 ); >;
float g_flCutout < Default( 0.0 ); >;

// Fixed-point NTMAP.C derivatives without overflowing the 32-bit product.
int3 StepUV(int3 delta, int span)
{
 int scale = 65536 / max(span,1);
 return (delta >> 16)*scale + int3((uint3(delta & 65535)*uint(scale)) >> 16);
}
uint PackUV(int2 coord)
{
 return (uint(coord.x) & 65535u) | (uint(coord.y) << 16);
}
int2 UnpackUV(uint pair)
{
 return int2((pair >> 10) & 63u,pair >> 26);
}
int3 UVEdge(int baseIndex, int2 indices, int y)
{
 int y0 = int(FaceData(baseIndex+indices.x).y);
 int y1 = int(FaceData(baseIndex+indices.y).y);
 int offset = baseIndex+int(FaceData(baseIndex).w);
 int3 a = int3(FaceData(offset+indices.x).xyz);
 int3 b = int3(FaceData(offset+indices.y).xyz);
 return a + StepUV(b-a,y1-y0)*(y-y0);
}
int2 ScanTexel(int baseIndex,int2 le,int2 re,int2 pixel,int x0,int x1,bool perspective)
{
 int3 a = UVEdge(baseIndex,le,pixel.y);
 int3 delta = StepUV(UVEdge(baseIndex,re,pixel.y)-a,x1-x0);
 int dx = pixel.x-x0;
 if (!perspective)
  return UnpackUV(PackUV(a.xy >> 6)+uint(dx)*PackUV(delta.xy >> 6));

 // TMAP_PER.ASM divides per pixel to dword alignment, then works in
 // 16-pixel groups. A steep final group reverts to individual divides.
 int aligned = (x0+3) & ~3;
 int fromStart = pixel.x-aligned;
 int start = pixel.x-(fromStart & 15);
 int3 b = a+(start-x0)*delta;
 int3 e = b+16*delta;
 bool tail = start+15>min(319,x1);
 if (fromStart<0 || min(319,x1)-aligned<15 || (tail && 3*b.z>=4*e.z))
 {
  int3 at = a+dx*delta;
  return (at.xy/max(1,at.z)) & 63;
 }
 // ZSHIFT=4, NBITS=4. The two 6.10 coordinates advance as one
 // packed register, including the carry out of the low half.
 int2 first = (b.xy*16)/max(1,b.z);
 int2 last = (e.xy*16)/max(tail ? 32 : 1,e.z);
 return UnpackUV(PackUV(first*64)+uint(pixel.x-start)*PackUV((last-first)*4));
}

// NTMAP.C advances light down the two polygon edges, then across
// the scanline. Use the original full-window lattice for these steps.
float FaceLight(Fragment i, inout int2 xy)
{
 if (i.polygon == 0 || g_matViewToProjection[3].w != 0) return i.light;
 // The 320x200 lattice covers the whole camera viewport, including
 // wide FOVs and subviews whose origin is offset inside the target.
 float2 viewport = (i.position.xy-g_vViewportOffset.xy)*g_vInvViewportSize.xy;
 float2 pixel = clamp(floor(viewport*float2(320,200)),0.0,float2(319,199));
 float4 first = FaceData(i.polygon);
 float3 a = first.xyz;
 int n = int(first.w);
 float2 left = float2(321,0), right = float2(-1,0);
 int2 le = 0, re = 0;
 for (int j=1; j<=n; ++j)
 {
  float3 b = j==n ? first.xyz : FaceData(i.polygon+j).xyz;
  if (pixel.y >= min(a.y,b.y) && pixel.y < max(a.y,b.y))
  {
   float3 top = a.y < b.y ? a : b;
   float3 bottom = a.y < b.y ? b : a;
   float inv = floor(65536.0/(bottom.y-top.y));
   float2 stepEdge = floor((bottom.xz-top.xz)*float2(65536,32)*inv/65536.0)/float2(65536,32);
   float2 edge = top.xz+stepEdge*(pixel.y-top.y);
   int2 ends = int2(j-1,j==n ? 0 : j);
   if (a.y>b.y) ends = ends.yx;
   if (edge.x < left.x) { left = edge; le = ends; }
   if (edge.x > right.x) { right = edge; re = ends; }
  }
  a = b;
 }
 float dx = floor(right.x)-floor(left.x);
 if (dx <= 0) return i.light;
 bool perspective = FaceData(i.polygon+n).w>0;
 // The DOS texel address is defined on the full-window VGA raster.
 // Other viewport sizes keep native-resolution texture coordinates.
 if (all(g_vViewportSize.xy==float2(320,200)) && pixel.x>=floor(left.x) && pixel.x<=floor(right.x))
  xy = ScanTexel(i.polygon,le,re,int2(pixel),int(left.x),int(right.x),perspective);
 float l = min(left.y,64512.0), r = min(right.y,64512.0);
 if (!perspective) { l=clamp(l,1024.0,63488.0); r=clamp(r,1024.0,63488.0); }
 float dl = floor((r-l)*32*floor(65536.0/dx)/65536.0);
 if (perspective && l*32+dx*dl < 0) dl += 12;
 else if (perspective && l*32+dx*dl > 2064384) dl -= 12;
 // TMAP_PER.ASM and TMAP_LL.ASM use BH as the fade row. Both
 // shift the increment arithmetically, then INC if it was negative.
 float step8 = floor(dl/256.0);
 if (step8 < 0) step8 += 1;
 float light8 = floor(l/8.0)+(pixel.x-floor(left.x))*step8;
 return saturate(light8/8192.0);
}

[shader("pixel")] float4 MainPs(Fragment i) : SV_Target0
{
 int2 xy = int2(frac(i.uv)*64.0) & 63;
 float light = FaceLight(i,xy);
 int index = int(round(g_tIndices.Load(int3(xy,0)).r*255.0));
 if (index == 255 && g_flCutout > 0.5) discard;
 int row = g_flUnlit > 0.5 ? 32 : min(31,int(light*32.0));
 // PALETTE.C adds to six-bit DAC values before emitting the display color.
 float3 dac = round(g_tFade.Load(int3(index,row,0)).rgb*63.0);
 float3 rgb = floor(min(dac+g_flWhite,63.0)*255.0/63.0)/255.0;
 float3 linearColor = lerp(rgb/12.92,pow((rgb+0.055)/1.055,2.4),step(0.04045,rgb));
 return float4(linearColor,1);
}

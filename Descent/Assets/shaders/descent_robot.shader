// HEADER: Description = "Descent polygon robots";
#include "sbox/pass.slangh"
Mode( Forward );
Mode( Default );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/features.slangh"
#include "sbox/shared.slangh"
#include "sbox/instancing.slangh"

struct Input
{
 float3 position : POSITION < Semantic( PosXyz ); >;
 float3 normal : NORMAL < Semantic( Normal ); >;
 float4 uv : TEXCOORD0 < Semantic( uvw ); >;
 uint instance : TEXCOORD13 < Semantic( InstanceTransformUv ); >;
};
struct PixelInput
{
 #include "sbox/common_pixel_input.slangh"
};
// Per draw, never written into the shared PIG material. Z selects mine lighting.
float3 g_vRobotLight < Attribute( "DescentRobotLight" ); Default3( 0, 0, 0 ); >;
[shader("vertex")] PixelInput MainVs(Input i)
{
 PixelInput o;
 float3x4 model = GetTransformMatrix(i.instance);
 float3 world=mul(model,float4(i.position,1));
 o.vPositionPs=Position3WsToPs(world);
 o.vPositionWs=world-g_vHighPrecisionLightingOffsetWs.xyz;
 o.vTextureCoords=i.uv;
 o.vVertexColor = GetExtraPerInstanceShaderData(i.instance).vTint;
 // INTERP.ASM op_tmappoly. Morph polygons have no engine glow override.
 float3 normal = normalize(mul(model,float4(i.normal,0)));
 float face = 0.25-0.75*dot(normal,g_vCameraDirWs.xyz);
 o.vNormalWs=normal;
 o.vTangentUWs=normalize(cross(normal,abs(normal.z)<0.99 ? float3(0,0,1) : float3(1,0,0)));
 o.vTangentVWs=cross(normal,o.vTangentUWs);
 o.vTextureCoords.z = i.uv.z>0.5 ? g_vRobotLight.y : g_vRobotLight.x*face;
 return o;
}

#include "sbox/pixel.slangh"
Texture2D g_tIndices < SrgbRead( false ); >;
Texture2D g_tFade < SrgbRead( false ); >;
Texture2D g_tColor < SrgbRead( true ); >;
SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
float g_flUnlit < Default( 0 ); >;
float g_flCutout < Default( 0 ); >;

[shader("pixel")] float4 MainPs(PixelInput i) : SV_Target0
{
 if (g_vRobotLight.z<0.5)
 {
  float4 rgba=g_tColor.Sample(g_sWrap,i.vTextureCoords.xy);
  if (g_flCutout>0.5 && rgba.a<0.5) discard;
  // Sandbox scenes use the game's lighting, like Lua's VertexLitGeneric.
  Material m=Material::Init();
  m.Albedo=rgba.rgb*i.vVertexColor.rgb;
  m.Normal=i.vNormalWs;
  m.Roughness=1;
  m.WorldTangentU=i.vTangentUWs;
  m.WorldTangentV=i.vTangentVWs;
  m.TextureCoords=i.vTextureCoords.xy;
  return ShadingModelStandard::Shade(i,m);
 }
 uint width,height;
 g_tIndices.GetDimensions(width,height);
 int2 xy=int2(frac(i.vTextureCoords.xy)*float2(width,height));
 int index=int(round(g_tIndices.Load(int3(xy,0)).r*255.0));
 if (index==255 && g_flCutout>0.5) discard;
 int row=g_flUnlit>0.5 || g_vRobotLight.z>1.5 ? 32 : min(31,int(saturate(i.vTextureCoords.z)*32.0));
 float3 rgb=g_tFade.Load(int3(index,row,0)).rgb;
 float3 linearColor=lerp(rgb/12.92,pow((rgb+0.055)/1.055,2.4),step(0.04045,rgb));
 return float4(linearColor,1)*i.vVertexColor;
}

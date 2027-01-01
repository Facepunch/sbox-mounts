// jediacademy_line: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Jedi Academy emissive camera-facing line";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "common/features.hlsl"

#define BLEND_MODE_ALREADY_SET 1
#include "common/shared.hlsl"

struct VertexInput
{
    float3 WorldPosition : POSITION < Semantic( None ); >;
    float3 Normal : NORMAL < Semantic( None ); >;
    float3 Tangent : TANGENT < Semantic( None ); >;
    float4 Color : COLOR0 < Semantic( None ); >;
    float2 TextureCoords : TEXCOORD0 < Semantic( None ); >;
};
struct PixelInput {
#include "common/pixelinput.hlsl"
};
#if ( PROGRAM == VFX_PROGRAM_VS )
    [shader( "vertex" )] PixelInput MainVs( const VertexInput v )
    {
        PixelInput i = (PixelInput)0;
        // SceneLineObject's camera-facing compute pass already emitted WORLD vertices.
        i.vPositionWs = v.WorldPosition - g_vHighPrecisionLightingOffsetWs.xyz;
        i.vPositionPs = Position3WsToPs(v.WorldPosition);
        i.vNormalWs = v.Normal;i.vVertexColor = v.Color;
        i.vTextureCoords = float4(v.TextureCoords,v.TextureCoords);
        i.vTangentUWs=v.Tangent;i.vTangentVWs=normalize(cross(v.Normal,v.Tangent));
        return i;
    }

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
    #include "common/pixel.hlsl"
    DynamicCombo( D_OPAQUE, 0..1, Sys( ALL ) );
    DynamicCombo( D_BLEND, 0..1, Sys( ALL ) );
    DynamicCombo( D_WIREFRAME, 0..1, Sys( ALL ) );
    DynamicCombo( D_ENABLE_LIGHTING, 0..1, Sys( ALL ) );
    CreateInputTexture2D(TextureColor,Srgb,8,"","_color","Material",Default4(1,1,1,1));
    Texture2D g_tColor < Channel(RGBA,Box(TextureColor),Srgb); SrgbRead(true); OutputFormat(RGBA8888); >;
    int SamplerIndex < Attribute("SamplerIndex"); >;
    float g_flJkaGlow < Attribute("JkaGlow"); Default(4); >;
    RenderState(CullMode,NONE);
    RenderState(DepthWriteEnable,false);
    RenderState(BlendEnable,true);
    RenderState(SrcBlend,SRC_ALPHA);
    RenderState(DstBlend,D_BLEND ? ONE : INV_SRC_ALPHA);
    [shader( "pixel" )] float4 MainPs(PixelInput i) : SV_Target0
    {
        float4 col=g_tColor.Sample(Bindless::GetSampler(SamplerIndex),i.vTextureCoords.xy);
        col*=float4(SrgbGammaToLinear(i.vVertexColor.rgb),i.vVertexColor.a);
        col.rgb*=g_flJkaGlow;
        return col;
    }

#endif // PS


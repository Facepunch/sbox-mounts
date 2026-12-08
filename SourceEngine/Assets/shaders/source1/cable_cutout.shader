// HEADER: Description = "Source alpha-tested cable";
#include "sbox/pass.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/shared.slangh"

struct VertexInput
{
	float3 position : POSITION < Semantic( None ); >;
	float3 normal : NORMAL < Semantic( None ); >;
	float4 color : COLOR0 < Semantic( None ); >;
	float2 uv : TEXCOORD0 < Semantic( None ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i;
	i.vPositionPs = Position3WsToPs( v.position );
	i.vPositionWs = v.position - g_vHighPrecisionLightingOffsetWs.xyz;
	i.vNormalWs = v.normal;
	i.vTextureCoords = float4( v.uv, v.uv );
	i.vVertexColor = v.color;
	return i;
}

#if PROGRAM == VFX_PROGRAM_PS
#include "sbox/pixel.slangh"
CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Material", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); SrgbRead( true ); OutputFormat( BC7 ); >;
float AlphaReference < Default( 0.7 ); >;
int SamplerIndex < Attribute( "SamplerIndex" ); >;
RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, true );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 texel = g_tColor.Sample( Bindless::GetSampler( SamplerIndex ), i.vTextureCoords.xy );
	clip( texel.a * i.vVertexColor.a - AlphaReference );
#if S_MODE_DEPTH
	return DepthNormals::Output( normalize( i.vNormalWs ), 1, 1 );
#else
	Material m = Material::Init( i.vPositionWithOffsetWs.xyz, i.vPositionSs );
	m.Albedo = texel.rgb * SrgbGammaToLinear( i.vVertexColor.rgb );
	m.Normal = m.GeometricNormal = normalize( i.vNormalWs );
	m.Roughness = 1;
	return ShadingModelStandard::Shade( m );
#endif
}
#endif

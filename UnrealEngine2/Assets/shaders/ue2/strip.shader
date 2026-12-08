// Particle strips arrive as world-space line vertices.
#include "sbox/pass.slangh"

Mode( Forward );
Feature( F_UE2_BLEND, 0..6, "Blending" );

#include "sbox/shared.slangh"
#define F_UE2_WRITE_DEPTH 0
#include "blendstate.slangh"
RenderState( CullMode, NONE );

struct VertexInput
{
	float3 Position : POSITION < Semantic( None ); >;
	float4 Color : COLOR0 < Semantic( None ); >;
	float2 UV : TEXCOORD0 < Semantic( None ); >;
};

struct PixelInput
{
	float4 Position : SV_Position;
	float4 Color : COLOR0;
	float2 UV : TEXCOORD0;
};

[shader( "vertex" )]
PixelInput MainVs( VertexInput v )
{
	PixelInput o;
	o.Position = Position3WsToPs( v.Position );
	o.Color = v.Color;
	o.UV = v.UV;
	return o;
}

CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Color", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

[shader( "fragment" )]
float4 MainPs( PixelInput i ) : SV_Target0
{
	return g_tColor.Sample( g_sAniso, i.UV ) * i.Color;
}

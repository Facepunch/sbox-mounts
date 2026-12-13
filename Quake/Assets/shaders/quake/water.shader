// HEADER: Description = "Quake liquid surface (turbulent warp)";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"

Mode( Forward );

Mode( Depth, S_MODE_DEPTH );
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#include "sbox/shared.slangh"
#include "sbox/procedural.slangh"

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
	PixelInput i = ProcessVertex( v );
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

SamplerState g_sSampler0 < Filter( Point ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float g_flAlpha < Default( 1.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init();
	m.Normal = float3( 0, 0, 1 );
	m.Roughness = 1;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;

	float2 uv = i.vTextureCoords.xy;

	float2 warp = uv + 0.125 * sin( uv.yx * 8.0 + g_flTime );

	float4 albedo = Tex2DS( g_tColor, g_sSampler0, warp );

	m.Albedo = float3( 0, 0, 0 );
	m.Emission = albedo.xyz * 2.0;
	m.Opacity = g_flAlpha;
	m.Normal = TransformNormal( m.Normal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = i.vTextureCoords.xy;

	return ShadingModelStandard::Shade( i, m );
}
#endif

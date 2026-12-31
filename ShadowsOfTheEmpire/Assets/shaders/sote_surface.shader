#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/shared.slangh"
#define CUSTOM_MATERIAL_INPUTS
struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 diffuse : COLOR0 < Semantic( Color ); >;
};
struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 diffuse : COLOR0;
};
#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.diffuse = v.diffuse;
	return FinalizeVertex( i );
}
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
// PC D3D state 22 = 1 at 4A55C6. Thin panels share their two sides.
RenderState( CullMode, NONE );
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
SamplerState g_sWrap < Filter( Bilinear ); AddressU( WRAP ); AddressV( WRAP ); >;
float4 g_vSoteScroll < Default4( 0, 0, 0, 0 ); >;
float g_flCityWater < Default( 0 ); >;
float4 g_vCityUV < Attribute( "SoteCityUV" ); Default4( 0, 0, 0, 0 ); >;
float g_flSoteWorldUV < Default( 0 ); >;
float g_flSoteFogEligible < Default( 0 ); >;
float4 g_vSoteFog < Attribute( "SoteFog" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSoteRange < Attribute( "SoteRange" ); Default4( 0, 0, 0, 0 ); >;
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	// PC 41496E, 48F0B5. The model stack is world space before the
	// separate camera transform. Wrap once every two native units.
	float2 uv = i.vTextureCoords.xy + g_flCityWater * g_vCityUV.xy;
	if ( g_flSoteWorldUV > 0 )
		uv = (i.vPositionWithOffsetWs.xy + g_vHighPrecisionLightingOffsetWs.xy) * g_flSoteWorldUV;
	if ( g_vSoteScroll.z > 0 )
	{
		float2 texels = frac( g_flTime * g_vSoteScroll.xy ) * g_vSoteScroll.zw;
		uv += floor( texels ) / g_vSoteScroll.zw;
	}
	float4 pixel = g_tColor.Sample( g_sWrap, uv );
	clip( pixel.a - 0.5 );
	float3 rgb = SrgbLinearToGamma( pixel.rgb ) * i.diffuse.rgb;
	if ( g_flSoteFogEligible > 0 && g_vSoteFog.w > 0 )
	{
		// W-fog uses the reciprocal of the PC transformed vertex RHW.
		float3 eyeRay = i.vPositionWithOffsetWs + (g_vHighPrecisionLightingOffsetWs.xyz - g_vCameraPositionWs);
		float depth = dot( eyeRay, g_vCameraDirWs );
		float amount = saturate( (depth - g_vSoteRange.x) / (g_vSoteRange.y - g_vSoteRange.x) );
		rgb = lerp( rgb, g_vSoteFog.rgb, amount );
	}
	return float4( SrgbGammaToLinear( rgb ), 1 );
}
#endif

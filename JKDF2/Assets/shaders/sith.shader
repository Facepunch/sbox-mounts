// Sith Engine surface & model shader (Doom-style point filtering)

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/common_features.slangh"

Feature( F_TRANSLUCENT, 0..1, "Translucent" );
Feature( F_VERTEX_COLOR, 0..1, "Vertex Color" );

#if ( PROGRAM == VFX_PROGRAM_VS )
StaticCombo( S_VERTEX_COLOR, F_VERTEX_COLOR, Sys( ALL ) );
#endif
#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#endif

#include "sbox/shared.slangh"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	#if ( PROGRAM == VFX_PROGRAM_VS ) && S_VERTEX_COLOR
		float4 vColor : COLOR0 < Semantic( Color ); >;
	#endif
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
	#if S_VERTEX_COLOR
		i.vVertexColor *= v.vColor;
	#endif
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

#if !S_TRANSLUCENT
	BoolAttribute( alphatest, true );
#endif

SamplerState g_sSampler0 < Filter( Point ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2DArray g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float g_flCelIndex < Attribute( "CelIndex" ); Default1( 0.0 ); >;
float g_flFps < Attribute( "FramesPerSecond" ); Default1( 0.0 ); >;
float g_flSelfIllum < Attribute( "SelfIllum" ); Default1( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::From( i );

	uint width, height, arrayCount;
	g_tColor.GetDimensions( width, height, arrayCount );
	float slice = g_flFps > 0.0
		? fmod( floor( g_flTime * g_flFps ), max( arrayCount, 1u ) )
		: clamp( floor( g_flCelIndex ), 0.0, max( float( arrayCount ) - 1.0, 0.0 ) );

	float4 color = g_tColor.Sample( g_sSampler0, float3( i.vTextureCoords.xy, slice ) );

	#if !S_TRANSLUCENT
		clip( color.a - 0.5 );
	#endif

	m.Albedo = color.rgb * i.vVertexColor.rgb;
	m.Normal = normalize( i.vNormalWs );
	m.TextureCoords = i.vTextureCoords.xy;
	m.Roughness = 1;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	m.TintMask = 1;
	#if S_TRANSLUCENT
		m.Opacity = color.a * i.vVertexColor.a * g_flOpacityScale;
	#else
		m.Opacity = 1;
	#endif
	m.Emission = m.Albedo * g_flSelfIllum;
	m.Transmission = 0;

	return ShadingModelStandard::Shade( i, m );
}
#endif

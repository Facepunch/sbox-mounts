HEADER
{
	Description = "Creation Engine trees that are far away";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Translucent" );
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
	#include "common/shared.hlsl"
	#include "creation/distant.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vCell : TEXCOORD4 < Semantic( None ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		// They turn around, but stay upright.
		float2 toward = g_vCameraPositionWs.xy - i.vPositionWs.xy;
		float2 right = normalize( float2( -toward.y, toward.x ) + float2( 0.0001, 0 ) );
		i.vPositionWs.xy += right * v.vCell.y;
		i.vPositionPs = Position3WsToPs( i.vPositionWs );
		i = FinalizeVertex( i );
		if ( IsLoaded( LoadedObjects, (int)v.vCell.x ) )
			i.vPositionPs = 0;
		return i;
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	#include "common/pixel.hlsl"
	#include "creation/shading.hlsl"

	SamplerState g_sClamp < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float4 color = g_tColor.Sample( g_sClamp, i.vTextureCoords.xy );
		Material m = Material::Init( i );
		m.Albedo = color.rgb;
		m.Opacity = color.a;
		// They're pictures of something round.
		m.Normal = float3( 0, 0, 1 );
		m.GeometricNormal = m.Normal;
		m.Roughness = 1;
		m.Metalness = 0;
		m.Emission = 0;
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.TextureCoords = i.vTextureCoords.xy;

		AdjustAlphaToCoverage( m );
		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
		#ifdef FORWARD_NORMALS_KEEP
			ForwardNormalsKeep( m.Normal, m.Roughness );
		#endif
		return ShadeSimple( m, 0, 30 );
	}
}

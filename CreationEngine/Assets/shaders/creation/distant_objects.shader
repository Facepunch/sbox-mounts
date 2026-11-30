HEADER
{
	Description = "Creation Engine objects that are far away";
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
	float4 vColor : COLOR0 < Semantic( Color ); >;
	float4 vCell : TEXCOORD4 < Semantic( None ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float4 vBakedColor : TEXCOORD14;
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vBakedColor = v.vColor;
		i = FinalizeVertex( i );
		// A triangle's corners are all in the same cell.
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

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Material,10/20", Default4( 0.5, 0.5, 1, 0 ) );
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	static const float Glossiness = 30;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float4 color = g_tColor.Sample( g_sWrap, uv );
		#if S_RENDER_BACKFACES
			float side = i.face ? 1 : -1;
		#else
			float side = 1;
		#endif

		Material m = Material::Init( i );
		m.Albedo = color.rgb * ToLinear( i.vBakedColor.rgb );
		m.Opacity = 1;
		#if S_ALPHA_TEST
			m.Opacity = color.a;
		#endif

		float3 local = g_tNormal.Sample( g_sWrap, uv ).xyz * 2 - 1;
		m.Normal = normalize( i.vTangentUWs * local.x + i.vTangentVWs * local.y + i.vNormalWs * local.z * side );
		m.GeometricNormal = i.vNormalWs * side;
		m.Roughness = 1;
		m.Metalness = 0;
		m.Emission = 0;
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.TextureCoords = uv;

		AdjustAlphaToCoverage( m );
		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
		#ifdef FORWARD_NORMALS_KEEP
			ForwardNormalsKeep( m.Normal, m.Roughness );
		#endif
		return ShadeSimple( m, 0, Glossiness );
	}
}

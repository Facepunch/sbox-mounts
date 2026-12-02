HEADER
{
	Description = "Source PBR";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Transparency" );
	Feature( F_TRANSLUCENT, 0..1, "Transparency" );
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput i )
	{
		return FinalizeVertex( ProcessVertex( i ) );
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	#include "common/pixel.hlsl"

	CreateInputTexture2D( SourceColor, Srgb, 8, "", "_color", "Material,10/10", Default3( 1, 1, 1 ) );
	CreateInputTexture2D( SourceNormal, Linear, 8, "", "_normal", "Material,10/20", Default3( 0.5, 0.5, 1 ) );
	CreateInputTexture2D( SourceMrao, Linear, 8, "", "_mrao", "Material,10/30", Default3( 0, 0.5, 1 ) );
	CreateInputTexture2D( SourceEmission, Srgb, 8, "", "_emission", "Material,10/40", Default3( 0, 0, 0 ) );
	Texture2D g_tColor < Channel( RGBA, Box( SourceColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGB, Box( SourceNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tMrao < Channel( RGB, Box( SourceMrao ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tEmission < Channel( RGB, Box( SourceEmission ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	float g_flSourceAlphaTestReference < Default( 0.5 ); >;
	float g_flSourceHasNormal < Default( 0 ); >;
	float g_flSourceNormalXY < Default( 0 ); >;
	float g_flSourceHasMrao < Default( 0 ); >;
	float g_flSourceHasEmission < Default( 0 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material material = Material::From( i );
		float2 uv = i.vTextureCoords.xy;
		float4 color = g_tColor.Sample( g_sAniso, uv );
		material.Albedo = color.rgb * i.vVertexColor.rgb;
		#if S_ALPHA_TEST
			clip( color.a - g_flSourceAlphaTestReference );
		#endif
		material.Opacity = color.a;
		if ( g_flSourceHasNormal > 0 )
		{
			float3 normal = g_tNormal.Sample( g_sAniso, uv ).rgb;
			if ( g_flSourceNormalXY > 0 )
			{
				float2 xy = normal.xy * 2.0 - 1.0;
				normal.z = sqrt( saturate( 1.0 - dot( xy, xy ) ) ) * 0.5 + 0.5;
			}
			material.Normal = TransformNormal( normal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		}

		float3 mrao = g_flSourceHasMrao > 0 ? g_tMrao.Sample( g_sAniso, uv ).rgb : float3( 0, 0.5, 1 );
		material.Metalness = mrao.r;
		material.Roughness = mrao.g;
		material.AmbientOcclusion = mrao.b;
		if ( g_flSourceHasEmission > 0 )
			material.Emission = g_tEmission.Sample( g_sAniso, uv ).rgb;

		return ShadingModelStandard::Shade( i, material );
	}
}

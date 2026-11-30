HEADER
{
	Description = "Creation Engine land";
}

FEATURES
{
	#include "common/features.hlsl"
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
	float4 vColor : COLOR0 < Semantic( Color ); >;
	float4 vWeightsA : TEXCOORD4 < Semantic( None ); >;
	float4 vWeightsB : TEXCOORD5 < Semantic( None ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float4 vBakedColor : TEXCOORD14;
	float4 vWeightsA : TEXCOORD15;
	float4 vWeightsB : TEXCOORD16;
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vBakedColor = v.vColor;
		i.vWeightsA = v.vWeightsA;
		i.vWeightsB = v.vWeightsB;
		return FinalizeVertex( i );
	}
}

PS
{
	#include "common/pixel.hlsl"
	#include "creation/shading.hlsl"

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	#define LAYER( n ) \
		CreateInputTexture2D( ColorMap##n, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) ); \
		CreateInputTexture2D( NormalMap##n, Linear, 8, "None", "_normal", "Material,10/20", Default4( 0.5, 0.5, 1, 0 ) ); \
		Texture2D g_tColor##n < Channel( RGBA, Box( ColorMap##n ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >; \
		Texture2D g_tNormal##n < Channel( RGBA, Box( NormalMap##n ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

	LAYER( 0 )
	LAYER( 1 )
	LAYER( 2 )
	LAYER( 3 )
	LAYER( 4 )
	LAYER( 5 )
	LAYER( 6 )
	LAYER( 7 )
	TextureAttribute( RepresentativeTexture, g_tColor0 );

	float g_flLayers < Default( 1 ); >;
	float g_flGlossiness < Default( 30 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float2 dx = ddx( uv ), dy = ddy( uv );
		float4 color = 0;
		float4 normal = 0;

		// Few have all of them.
		#define ADD( n, weight ) \
			if ( g_flLayers > n && weight > 0.001 ) \
			{ \
				color += g_tColor##n.SampleGrad( g_sWrap, uv, dx, dy ) * weight; \
				normal += g_tNormal##n.SampleGrad( g_sWrap, uv, dx, dy ) * weight; \
			}
		ADD( 0, i.vWeightsA.x )
		ADD( 1, i.vWeightsA.y )
		ADD( 2, i.vWeightsA.z )
		ADD( 3, i.vWeightsA.w )
		ADD( 4, i.vWeightsB.x )
		ADD( 5, i.vWeightsB.y )
		ADD( 6, i.vWeightsB.z )
		ADD( 7, i.vWeightsB.w )

		Material m = Material::Init( i );
		m.Albedo = color.rgb * ToLinear( i.vBakedColor.rgb ) * i.vVertexColor.rgb;
		m.Opacity = 1;

		// Green points along V, which is how the vertices' tangent frames are built.
		float3 local = normal.xyz * 2 - 1;
		m.Normal = normalize( i.vTangentUWs * local.x + i.vTangentVWs * local.y + i.vNormalWs * max( local.z, 0.01 ) );
		m.GeometricNormal = i.vNormalWs;
		m.Roughness = pow( 2 / (g_flGlossiness + 2), 0.25 );
		m.Metalness = 0;
		m.Emission = 0;
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.TextureCoords = uv;

		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
		Decals::Apply( m.WorldPosition, m );
		#ifdef FORWARD_NORMALS_KEEP
			ForwardNormalsKeep( m.Normal, m.Roughness );
		#endif
		return ShadeSimple( m, normal.aaa, g_flGlossiness );
	}
}

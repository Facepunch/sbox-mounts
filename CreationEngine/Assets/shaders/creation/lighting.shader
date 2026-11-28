HEADER
{
	Description = "Creation Engine lit surface";
}

FEATURES
{
	#include "sbox/common_features.slangh"
	Feature( F_ALPHA_TEST, 0..1, "Translucent" );
	Feature( F_TRANSLUCENT, 0..1, "Translucent" );
	FeatureRule( Allow1( F_ALPHA_TEST, F_TRANSLUCENT ), "Blending and alpha testing are exclusive" );
	FeatureRule( Requires1( F_ADDITIVE_BLEND, F_TRANSLUCENT ), "Additive requires translucency" );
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
	#include "sbox/shared.slangh"
}

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vBakedColor : TEXCOORD14;
};

VS
{
	#include "sbox/vertex.slangh"
	float g_flDecal < Default( 0 ); >;

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vBakedColor = v.vColor;
		i = FinalizeVertex( i );
		// Lift decals off of the surface they're drawn on.
		i.vPositionPs.z *= 1 + g_flDecal * 0.0005;
		return i;
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
	#include "sbox/pixel.slangh"

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Material,10/20", Default4( 0.5, 0.5, 1, 0 ) );
	CreateInputTexture2D( GlowMap, Srgb, 8, "None", "_color", "Material,10/30", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( ReflectionMap, Linear, 8, "None", "_mask", "Material,10/40", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	Texture2D g_tGlow < Channel( RGBA, Box( GlowMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tReflection < Channel( RGBA, Box( ReflectionMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float g_flAlpha < Default( 1 ); >;
	float g_flAlphaClip < Default( 0 ); >;
	float g_flSpecular < Default( 0 ); >;
	float g_flGlossRoughness < Default( 0.4 ); >;
	float g_flReflection < Default( 0 ); >;
	float g_flReflectionFromSpecular < Default( 0 ); >;
	float g_flGlowMap < Default( 0 ); >;
	float3 g_vEmission < Default3( 0, 0, 0 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float4 color = g_tColor.Sample( g_sWrap, uv );
		float4 normal = g_tNormal.Sample( g_sWrap, uv );
		float side = i.face ? 1 : -1;

		Material m = Material::Init( i );
		// Skyrim lights in gamma space, where its vertex colors are applied.
		m.Albedo = color.rgb * pow( max( i.vBakedColor.rgb, 0 ), 2.2 ) * i.vVertexColor.rgb;
		#if S_TRANSLUCENT || S_ALPHA_TEST
			m.Opacity = color.a * i.vBakedColor.a * g_flAlpha * i.vVertexColor.a;
		#else
			// Alpha has other uses in textures that aren't blended or tested.
			m.Opacity = 1;
		#endif
		#if S_TRANSLUCENT
			clip( m.Opacity - g_flAlphaClip );
		#endif

		// Green points along V, which is how the vertices' tangent frames are built.
		float3 local = normal.xyz * 2 - 1;
		m.Normal = normalize( i.vTangentUWs * local.x + i.vTangentVWs * local.y + i.vNormalWs * local.z * side );

		float specular = saturate( normal.a * g_flSpecular );
		m.Roughness = lerp( 1, g_flGlossRoughness, specular );
		// Environment maps were how the game did metal, so leave it to the scene's reflections.
		m.Metalness = saturate( g_flReflection * lerp( g_tReflection.Sample( g_sWrap, uv ).r, normal.a, g_flReflectionFromSpecular ) );

		float3 emission = g_flGlowMap > 0.5 ? g_tGlow.Sample( g_sWrap, uv ).rgb : m.Albedo;
		m.Emission = emission * g_vEmission;
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.TextureCoords = uv;
		return ShadingModelStandard::Shade( i, m );
	}
}

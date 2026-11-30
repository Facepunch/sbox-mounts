HEADER
{
	Description = "Creation Engine land that's far away";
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
	#include "creation/distant.hlsl"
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

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		return FinalizeVertex( i );
	}
}

PS
{
	#include "common/pixel.hlsl"
	#include "creation/shading.hlsl"

	SamplerState g_sClamp < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Material,10/20", Default4( 0.5, 1, 0.5, 0 ) );
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	CreateInputTexture2D( NoiseMap, Linear, 8, "None", "_mask", "Material,10/30", Default4( 0.215, 0.215, 0.215, 1 ) );
	Texture2D g_tNoise < Channel( RGBA, Box( NoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	static const float Glossiness = 30;
	static const float NoiseTiles = 3;

	// Its textures are brighter than the land's, which the game makes up for, in gamma space.
	float3 Darken( float3 color, float noise )
	{
		float bright = smoothstep( 0, 1, (dot( color, 0.55 ) - 0.4) / 0.6 ) * 0.8;
		return color * (lerp( noise, 0.37, bright ) / 1.2 + 0.37);
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float3 position = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
		clip( IsLandLoaded( position ) ? -1 : 1 );

		Material m = Material::Init( i );
		float3 color = ToGamma( g_tColor.Sample( g_sClamp, i.vTextureCoords.xy ).rgb );
		m.Albedo = ToLinear( Darken( color, g_tNoise.Sample( g_sWrap, i.vTextureCoords.xy * NoiseTiles ).r ) );
		m.Opacity = 1;

		// In the game's space, with up as the second.
		float3 local = g_tNormal.Sample( g_sClamp, i.vTextureCoords.xy ).xyz * 2 - 1;
		m.Normal = normalize( float3( local.z, -local.x, max( local.y, 0.05 ) ) );
		m.GeometricNormal = m.Normal;
		m.Roughness = 1;
		m.Metalness = 0;
		m.Emission = 0;
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.TextureCoords = i.vTextureCoords.xy;

		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
		#ifdef FORWARD_NORMALS_KEEP
			ForwardNormalsKeep( m.Normal, m.Roughness );
		#endif
		return ShadeSimple( m, 0, Glossiness );
	}
}

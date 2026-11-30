HEADER
{
	Description = "Creation Engine grass";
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
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float4 vBakedColor : TEXCOORD14;
};

VS
{
	#include "common/vertex.hlsl"

	float GrassDistance < Attribute( "GrassDistance" ); Default( 4000 ); >;
	float WavePeriod < Attribute( "WavePeriod" ); Default( 300 ); >;

	// How far the wind moves the tips, in inches, and what the game's periods are to seconds.
	static const float Sway = 4;
	static const float PeriodScale = 0.005;

	PixelInput MainVs( VertexInput v )
	{
		float3x4 transform = GetTransformMatrix( v.nInstanceTransformID );
		float3 origin = mul( transform, float4( 0, 0, 0, 1 ) );

		PixelInput i = ProcessVertex( v );
		i.vBakedColor = v.vColor;
		// It's lit as the ground that it stands on is.
		i.vNormalWs = normalize( mul( transform, float4( 0, 0, 1, 0 ) ) );

		// It shrinks away into the ground.
		float distance = length( origin - g_vCameraPositionWs );
		float size = saturate( (GrassDistance - distance) / (GrassDistance * 0.25) );
		i.vPositionWs = lerp( origin, i.vPositionWs, size );

		// Alpha is how much of the wind there is.
		float phase = g_flTime / max( WavePeriod * PeriodScale, 0.1 ) * 6.2832 + dot( origin.xy, float2( 0.011, 0.017 ) );
		i.vPositionWs.xy += float2( sin( phase ), cos( phase * 0.7 ) ) * Sway * v.vColor.a * size;
		i.vPositionPs = Position3WsToPs( i.vPositionWs );
		return FinalizeVertex( i );
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	#include "common/pixel.hlsl"
	#include "creation/shading.hlsl"

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sClamp < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float g_flClamp < Default( 0 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		// Some are triangles that reach past the texture's edges, where it would start over with the dense end of it.
		float2 uv = i.vTextureCoords.xy;
		float2 dx = ddx( uv ), dy = ddy( uv );
		float4 color = g_flClamp > 0.5 ? g_tColor.SampleGrad( g_sClamp, uv, dx, dy ) : g_tColor.SampleGrad( g_sWrap, uv, dx, dy );
		Material m = Material::Init( i );
		m.Albedo = color.rgb * ToLinear( i.vBakedColor.rgb * i.vVertexColor.rgb );
		#if S_ALPHA_TEST
			m.Opacity = color.a;
		#else
			m.Opacity = 1;
		#endif
		m.Normal = normalize( i.vNormalWs );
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

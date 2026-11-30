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

	// How far the wind moves the tips, in inches. Weathers have that in the game, along with its direction.
	static const float Sway = 8;
	// How quickly it changes with time and place. The game has a place's part as 1 / 128 of its units.
	static const float TimeScale = 6.28318 / 600 * 0.4;
	static const float PlaceScale = 0.4 / (128 * 0.5625);
	static const float Pi = 3.141593;

	// How far the wind is along its way.
	float Wind( float2 place )
	{
		// The game's east is the scene's right, and its north is forward.
		float phase = g_flTime * WavePeriod * TimeScale - (place.x - place.y) * PlaceScale;
		float wave = Pi * sin( phase );
		return (sin( wave ) + sin( 2 * wave )) * 0.3 + cos( Pi * cos( phase ) ) * 0.2;
	}

	PixelInput MainVs( VertexInput v )
	{
		float3x4 transform = GetTransformMatrix( v.nInstanceTransformID );
		float3 origin = mul( transform, float4( 0, 0, 0, 1 ) );

		PixelInput i = ProcessVertex( v );
		i.vBakedColor = v.vColor;
		// It's lit as the ground that it stands on is.
		i.vNormalWs = normalize( mul( transform, float4( 0, 0, 1, 0 ) ) );

		// Alpha is how much of the wind there is.
		i.vPositionWs.xy += float2( 0.7071, 0.7071 ) * Wind( origin.xy ) * Sway * 0.5 * v.vColor.a * v.vColor.a;
		i.vPositionPs = Position3WsToPs( i.vPositionWs );

		// Nothing else has a use for alpha, so it's how much is left of what's far away.
		float distance = length( i.vPositionWs - g_vCameraPositionWs );
		i.vBakedColor.a = saturate( (GrassDistance - distance) / (GrassDistance * 0.25) );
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
			m.Opacity = color.a * i.vBakedColor.a;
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
		Received received = Receive( m, CalculatePositionToCameraDirWs( m.WorldPosition ), 30, false );
		return Finish( m, received, ToGamma( m.Albedo ) * received.Diffuse, 0 );
	}
}

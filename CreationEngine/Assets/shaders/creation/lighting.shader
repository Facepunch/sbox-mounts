HEADER
{
	Description = "Creation Engine lit surface";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Translucent" );
	Feature( F_TRANSLUCENT, 0..1, "Translucent" );
	Feature( F_ANIMATED, 0..1, "Animation" );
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
	#include "common/pixel.hlsl"
	#include "creation/animation.hlsl"
	#include "creation/shading.hlsl"

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Material,10/20", Default4( 0.5, 0.5, 1, 0 ) );
	CreateInputTexture2D( GlowMap, Srgb, 8, "None", "_color", "Material,10/30", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( ReflectionMap, Linear, 8, "None", "_mask", "Material,10/40", Default4( 1, 1, 1, 1 ) );
	CreateInputTextureCube( EnvironmentMap, Srgb, 8, "None", "_cube", "Material,10/50", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	Texture2D g_tGlow < Channel( RGBA, Box( GlowMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tReflection < Channel( RGBA, Box( ReflectionMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	// Reflections are added to the rest in gamma space.
	TextureCube g_tEnvironment < Channel( RGBA, Box( EnvironmentMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float g_flAlpha < Default( 1 ); >;
	float g_flAlphaClip < Default( 0 ); >;
	float3 g_vSpecular < Default3( 0, 0, 0 ); >;
	float g_flSpecularStrength < Default( 1 ); >;
	float g_flSpecularMap < Default( 0 ); >;
	float g_flGlossiness < Default( 80 ); >;
	float g_flReflection < Default( 0 ); >;
	float g_flReflectionMap < Default( 0 ); >;
	float g_flReflectionFromSpecular < Default( 0 ); >;
	float g_flGlowMap < Default( 0 ); >;
	float3 g_vEmission < Default3( 0, 0, 0 ); >;
	float g_flBrightness < Default( 1 ); >;
	float g_flEmits < Default( 0 ); >;

	CreateInputTexture2D( TintMap, Srgb, 8, "None", "_color", "Material,10/60", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tTint < Channel( RGBA, Box( TintMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	// Which of the kinds below, if any.
	float g_flTint < Default( 0 ); >;
	float3 g_vTint < Default3( 0.5, 0.5, 0.5 ); >;

	static const float TintFace = 1;
	static const float TintSkin = 2;
	static const float TintHair = 3;

	// What's emitted is in gamma space, and is part of the light on the surface.
	float4 Shade( Material m, float3 emission, float3 specular, float glossiness, float reflection )
	{
		float3 view = CalculatePositionToCameraDirWs( m.WorldPosition );
		Received received = Receive( m, view, glossiness );

		received.Diffuse += emission;

		float3 color = ToGamma( m.Albedo ) * received.Diffuse;
		if ( reflection > 0 )
		{
			// Cubemaps are in the game's space. What they reflect is as bright as the surface is lit.
			float3 direction = reflect( -view, m.Normal );
			color += g_tEnvironment.Sample( g_sWrap, float3( -direction.y, direction.x, direction.z ) ).rgb * reflection * received.Diffuse;
		}

		return Finish( m, received, Combine( color, received.Specular * specular ), specular );
	}

	// Suits a surface to whoever it's part of, in gamma space. Hair's vertex colors only have how much it's tinted, in green.
	float3 ApplyTint( float3 color, float2 uv, float amount )
	{
		if ( g_flTint == TintHair )
			return color * lerp( 1, g_vTint, amount );
		float3 tint = g_flTint == TintFace ? g_tTint.Sample( g_sWrap, uv ).rgb : g_vTint;
		color = color * color + 2 * tint * color * (1 - color);
		// The game only does this to skin.
		return g_flTint == TintSkin ? color * float3( 1.011719, 0.996094, 1.011719 ) : color;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = AnimateTexCoord( i.vTextureCoords.xy );
		float4 color = g_tColor.Sample( g_sWrap, uv );
		if ( g_flTint != 0 )
			color.rgb = ToLinear( ApplyTint( ToGamma( color.rgb ), uv, i.vBakedColor.g ) );
		float4 normal = g_tNormal.Sample( g_sWrap, uv );
		#if S_RENDER_BACKFACES
			float side = i.face ? 1 : -1;
		#else
			float side = 1;
		#endif

		Material m = Material::Init( i );
		// Skyrim lights in gamma space, where its vertex colors are applied.
		float3 baked = g_flTint == TintHair ? float3( 1, 1, 1 ) : i.vBakedColor.rgb;
		m.Albedo = color.rgb * ToLinear( baked ) * i.vVertexColor.rgb;
		#if S_TRANSLUCENT || S_ALPHA_TEST
			m.Opacity = color.a * i.vBakedColor.a * Animate( ChannelAlpha, g_flAlpha ) * i.vVertexColor.a;
		#else
			// Alpha has other uses in textures that aren't blended or tested.
			m.Opacity = 1;
		#endif
		#if S_ALPHA_TEST
			m.Opacity = AnimateAlphaTest( m.Opacity );
		#elif S_TRANSLUCENT
			clip( m.Opacity - Animate( ChannelAlphaThreshold, g_flAlphaClip ) );
		#endif

		// Green points along V, which is how the vertices' tangent frames are built.
		float3 local = normal.xyz * 2 - 1;
		m.Normal = normalize( i.vTangentUWs * local.x + i.vTangentVWs * local.y + i.vNormalWs * local.z * side );

		m.GeometricNormal = i.vNormalWs * side;
		// Only for what's drawn over the surface, such as decals and screen space reflections.
		float glossiness = max( Animate( ChannelGlossiness, g_flGlossiness ), 1 );
		m.Roughness = pow( 2 / (glossiness + 2), 0.25 );
		m.Metalness = 0;

		m.Emission = 0;
		float3 emission = 0;
		if ( g_flEmits > 0.5 )
			emission = Animate( ChannelEmissiveColor, g_vEmission ) * max( Animate( ChannelEmissiveMultiple, g_flBrightness ), 0 );
		if ( g_flGlowMap > 0.5 )
			emission *= ToGamma( g_tGlow.Sample( g_sWrap, uv ).rgb );
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.TextureCoords = uv;

		if ( !DepthNormals::WantsDepthNormals() )
			Decals::Apply( m.WorldPosition, m );
		AdjustAlphaToCoverage( m );
		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
		#ifdef FORWARD_NORMALS_KEEP
			ForwardNormalsKeep( m.Normal, m.Roughness );
		#endif

		float reflection = 0;
		if ( g_flReflectionMap > 0.5 )
			reflection = Animate( ChannelEnvironmentScale, g_flReflection ) * lerp( g_tReflection.Sample( g_sWrap, uv ).r, normal.a, g_flReflectionFromSpecular );
		float3 specular = 0;
		if ( g_flSpecularMap > 0.5 )
			specular = Animate( ChannelSpecularColor, g_vSpecular ) * Animate( ChannelSpecularStrength, g_flSpecularStrength ) * normal.a;
		return Shade( m, emission, specular, glossiness, reflection );
	}
}

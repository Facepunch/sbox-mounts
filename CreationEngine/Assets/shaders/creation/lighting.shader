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
	static const float TintHair = 3;

	static const float Gamma = 2.2;

	float3 ToGamma( float3 color ) { return pow( max( color, 0 ), 1 / Gamma ); }
	float3 ToLinear( float3 color ) { return pow( max( color, 0 ), Gamma ); }

	// What reaches a surface, in gamma space.
	struct Received
	{
		float3 Diffuse;
		float3 Specular;
		float Glossiness;

		[mutating]
		void Add( Material m, float3 view, float3 direction, float3 color, bool diffuse, bool specular )
		{
			if ( diffuse )
				Diffuse += color * saturate( dot( m.Normal, direction ) );
			if ( specular )
				Specular += color * pow( saturate( dot( m.Normal, normalize( direction + view ) ) ), Glossiness );
		}
	};

	// How much of a light gets to a surface through the distance between them, in gamma space.
	float Attenuation( Material m, Light light )
	{
		float attenuation = pow( max( light.Attenuation, 0 ), 1 / Gamma );
		if ( light.LightData.Type == LightType::LightTypeDirectional )
			return attenuation;

		float distance = saturate( length( light.LightData.GetPosition() - m.WorldPosition ) / light.LightData.Radius );
		// Only the mount's own point lights have no quadratic falloff, as a fit to this for what isn't lit in gamma space.
		if ( light.LightData.QuadraticFalloff == 0 )
			return 1 - distance * distance;
		// Others would end in a hard edge.
		return attenuation * saturate( (1 - distance) * 4 );
	}

	// Skyrim adds everything up in gamma space, which shapes its shading as much as the lights do.
	float4 Shade( Material m, float3 specular, float glossiness, float reflection )
	{
		float3 view = CalculatePositionToCameraDirWs( m.WorldPosition );
		// Shadow lookups use this, and need it from outside the loop.
		float3 receiver = normalize( m.GeometricNormal );

		Received received = { float3( 0, 0, 0 ), float3( 0, 0, 0 ), glossiness };
		uint count = Light::Count( m.ScreenPosition );
		for ( uint index = 0; index < count; index++ )
		{
			Light light = Light::From( m.WorldPosition, m.ScreenPosition, index, m.LightmapUV, receiver );
			if ( light.Attenuation * light.Visibility > 0 )
				received.Add( m, view, light.Direction, ToGamma( light.Color * light.Visibility ) * Attenuation( m, light ), light.LightData.IsDiffuseEnabled(), light.LightData.IsSpecularEnabled() );
		}

		// A sun that isn't baked isn't in that list.
		if ( g_DirectionalLightEnabled && !LightmappedLight::UsesLightmaps() && !ProbeLight::UsesProbes() )
		{
			float visibility = g_DirectionalLightCascadeCount > 0 ? DirectionalLightShadow::GetVisibility( m.WorldPosition, receiver, m.ScreenPosition ) : 1;
			received.Add( m, view, -g_DirectionalLightDirection.xyz, ToGamma( g_DirectionalLightColor.rgb * visibility ), true, true );
		}

		float occlusion = m.AmbientOcclusion;
		#if !S_TRANSLUCENT
			occlusion *= ScreenSpaceAmbientOcclusion::Sample( m.ScreenPosition );
		#endif
		received.Diffuse += ToGamma( AmbientLight::From( m.WorldPosition, m.ScreenPosition, m.Normal ) * occlusion );

		float3 color = ToGamma( m.Albedo ) * received.Diffuse + received.Specular * specular;
		if ( reflection > 0 )
		{
			// Cubemaps are in the game's space. What they reflect is as bright as the surface is lit.
			float3 direction = reflect( -view, m.Normal );
			color += g_tEnvironment.Sample( g_sWrap, float3( -direction.y, direction.x, direction.z ) ).rgb * reflection * received.Diffuse;
		}

		float4 result = float4( ToLinear( color ) + m.Emission, m.Opacity );
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
		{
			LightingTerms_t terms = InitLightingTerms();
			terms.vDiffuse = ToLinear( received.Diffuse );
			terms.vSpecular = ToLinear( received.Specular * specular );
			return ShadingModelStandard::DoToolsVis( result, m, terms );
		}
		if ( g_bFogEnabled )
			result.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, result.rgb );
		return result;
	}

	// Suits a surface to whoever it's part of, in gamma space.
	float3 ApplyTint( float3 color, float2 uv )
	{
		if ( g_flTint == TintHair )
			return color * g_vTint;
		float3 tint = g_flTint == TintFace ? g_tTint.Sample( g_sWrap, uv ).rgb : g_vTint;
		return color * color + 2 * tint * color * (1 - color);
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = AnimateTexCoord( i.vTextureCoords.xy );
		float4 color = g_tColor.Sample( g_sWrap, uv );
		if ( g_flTint != 0 )
			color.rgb = ToLinear( ApplyTint( ToGamma( color.rgb ), uv ) );
		float4 normal = g_tNormal.Sample( g_sWrap, uv );
		#if S_RENDER_BACKFACES
			float side = i.face ? 1 : -1;
		#else
			float side = 1;
		#endif

		Material m = Material::Init( i );
		// Skyrim lights in gamma space, where its vertex colors are applied.
		m.Albedo = color.rgb * pow( max( i.vBakedColor.rgb, 0 ), 2.2 ) * i.vVertexColor.rgb;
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

		float3 emission = g_flGlowMap > 0.5 ? g_tGlow.Sample( g_sWrap, uv ).rgb : m.Albedo;
		m.Emission = 0;
		if ( g_flEmits > 0.5 )
			m.Emission = emission * Animate( ChannelEmissiveColor, g_vEmission ) * max( Animate( ChannelEmissiveMultiple, g_flBrightness ), 0 );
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
		return Shade( m, specular, glossiness, reflection );
	}
}

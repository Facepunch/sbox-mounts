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
	Feature( F_SPECIAL, 0..1, "Special" );
	Feature( F_PROJECTED, 0..1, "Special" );
	Feature( F_COVERED, 0..1, "Special" );
	FeatureRule( Allow1( F_COVERED, F_PROJECTED, F_ALPHA_TEST, F_TRANSLUCENT ), "Covers are only on what's solid" );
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
	StaticCombo( S_SPECIAL, F_SPECIAL, Sys( ALL ) );
	StaticCombo( S_PROJECTED, F_PROJECTED, Sys( ALL ) );
	StaticCombo( S_COVERED, F_COVERED, Sys( ALL ) );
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

	// What only some surfaces have to them. Everything's in gamma space.
	#if S_SPECIAL
		CreateInputTexture2D( SpecularMap, Linear, 8, "None", "_mask", "Special,20/10", Default4( 0, 0, 0, 0 ) );
		CreateInputTexture2D( ThroughMap, Linear, 8, "None", "_color", "Special,20/20", Default4( 0, 0, 0, 0 ) );
		CreateInputTexture2D( DetailMap, Linear, 8, "None", "_color", "Special,20/30", Default4( 1, 1, 1, 1 ) );
		CreateInputTexture2D( InnerMap, Linear, 8, "None", "_color", "Special,20/40", Default4( 1, 1, 1, 1 ) );
		// The highlights of what has model space normals, or else the light that gets through from behind.
		Texture2D g_tSpecular < Channel( RGBA, Box( SpecularMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
		// The light that gets through otherwise.
		Texture2D g_tThrough < Channel( RGBA, Box( ThroughMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
		Texture2D g_tDetail < Channel( RGBA, Box( DetailMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
		Texture2D g_tInner < Channel( RGBA, Box( InnerMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

		float g_flModelSpace < Default( 0 ); >;
		float g_flBack < Default( 0 ); >;
		float g_flEye < Default( 0 ); >;
		float g_flStrands < Default( 0 ); >;
		// How far light wraps around, which is less than nothing if it doesn't.
		float g_flSoftness < Default( -1 ); >;
		// How narrow the light around the edges is, if there's any.
		float g_flRim < Default( 0 ); >;
		float g_flDetail < Default( 0 ); >;
		float g_flInner < Default( 0 ); >;
		// How far down it is, how much the surface bends the view, and the scale of its texture.
		float4 g_vInner < Default4( 0, 0, 1, 1 ); >;

		// What's underneath a surface, and how much of it is seen.
		float4 LookInside( float3 localNormal, float3 localView, float2 uv, float facing, float opacity )
		{
			float3 bend = lerp( float3( 0, 0, 1 ), localNormal, g_vInner.y );
			float3 direction = reflect( -localView, bend );
			float depth = g_tInner.Sample( g_sWrap, uv ).a * g_vInner.x / 1024;
			float2 offset = direction.xy * depth / max( abs( direction.z ), 0.001 );
			return float4( g_tInner.Sample( g_sWrap, uv * g_vInner.zw + offset ).rgb, saturate( facing ) * (1 - opacity) );
		}
	#endif

	#if S_PROJECTED || S_COVERED
		CreateInputTexture2D( ProjectionMap, Linear, 8, "None", "_color", "Special,20/50", Default4( 1, 1, 1, 1 ) );
		CreateInputTexture2D( ProjectionNoiseMap, Linear, 8, "None", "_mask", "Special,20/60", Default4( 1, 1, 1, 1 ) );
		Texture2D g_tProjection < Channel( RGBA, Box( ProjectionMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
		Texture2D g_tProjectionNoise < Channel( RGBA, Box( ProjectionNoiseMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
		// How much noise there is, how far up a surface has to face, and how many times the noise repeats in an inch.
		float3 g_vProjection < Default3( 0, 0, 1 ); >;

		// How much of what's on top there is at a place.
		float ProjectedAmount( float2 position, float facing, float coverable )
		{
			return facing * coverable - g_vProjection.y - g_vProjection.x * g_tProjectionNoise.Sample( g_sWrap, position * g_vProjection.z ).r;
		}
	#endif

	#if S_COVERED
		// What covers what faces some way, with a material of its own.
		float3 g_vCoverDirection < Default3( 0, 0, 1 ); >;
		float3 g_vCoverU < Default3( 1, 0, 0 ); >;
		float3 g_vCoverV < Default3( 0, 1, 0 ); >;
		// How many times its texture repeats in an inch.
		float g_flCoverScale < Default( 1 ); >;
		// How much there is of the normals underneath.
		float g_flCoverRelief < Default( 1 ); >;
		float g_flCoverGlossiness < Default( 80 ); >;
		float3 g_vCoverSpecular < Default3( 0, 0, 0 ); >;
		float3 g_vCoverEmission < Default3( 0, 0, 0 ); >;
		// How closely a reflection has to point at a light to glint, which is more than it ever does if there's none of that.
		float g_flCoverGlint < Default( 2 ); >;
	#endif

	#if S_PROJECTED
		float3 g_vProjectionColor < Default3( 1, 1, 1 ); >;

		// How many times the texture on top repeats for each time that its noise does.
		static const float ProjectionScale = 0.2;

		// Covers what faces up, such as with snow.
		float3 Project( float3 color, float3 position, float3 normal, float coverable )
		{
			float amount = ProjectedAmount( position.xy, normal.z, coverable );
			float3 top = g_tProjection.Sample( g_sWrap, position.xy * g_vProjection.z * ProjectionScale ).rgb * g_vProjectionColor;
			return lerp( color, top, smoothstep( 0, 1, (amount + 0.1) * 5 ) );
		}
	#endif

	// What's emitted is in gamma space, and is part of the light on the surface. So is what's underneath, along with how
	// much of it is seen. What's covered has nothing special left to it.
	float4 Shade( Material m, Received received, float3 view, float3 emission, float3 specular, float reflection, float3 reflectionNormal, float4 inner, bool covered )
	{
		AddLights( received, m, view, reflectionNormal, true );

		#if S_SPECIAL
		if ( !covered )
		{
			float3 through = g_flSoftness >= 0 ? received.Soft : 0;
			if ( g_flRim > 0 )
				through += received.Rim * pow( 1 - saturate( dot( m.Normal, view ) ), g_flRim );
			if ( g_flSoftness >= 0 || g_flRim > 0 )
				received.Diffuse += through * g_tThrough.Sample( g_sWrap, m.TextureCoords ).rgb;
			if ( g_flBack > 0.5 )
				received.Diffuse += received.Back * g_tSpecular.Sample( g_sWrap, m.TextureCoords ).rgb;
		}
		#endif

		float3 lit = received.Diffuse;
		received.Diffuse += emission;

		float3 color = lerp( ToGamma( m.Albedo ) * received.Diffuse, inner.rgb * lit, inner.a );
		if ( reflection > 0 )
		{
			// Cubemaps are in the game's space. What they reflect is as bright as the surface is lit.
			float3 direction = reflect( -view, reflectionNormal );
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
		#if S_SPECIAL
			// Leaves it as it is at (63, 64, 63) out of 255.
			if ( g_flDetail > 0.5 )
				color *= (g_tDetail.Sample( g_sWrap, uv ).rgb + float3( 0.003922, 0, 0.003922 )) * 3.984375;
		#endif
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
		// Green points along V, which is how the vertices' tangent frames are built.
		float3 local = normal.xyz * 2 - 1;
		#if S_SPECIAL
			// Green points up instead, and the frames are the model's own axes.
			bool isModelSpace = g_flModelSpace > 0.5;
			if ( isModelSpace )
			{
				local = local.xzy;
				side = 1;
			}
		#endif
		m.Normal = normalize( i.vTangentUWs * local.x + i.vTangentVWs * local.y + i.vNormalWs * local.z * side );
		m.GeometricNormal = i.vNormalWs * side;
		float highlights = normal.a;
		#if S_SPECIAL
			if ( isModelSpace )
			{
				m.GeometricNormal = m.Normal;
				highlights = g_tSpecular.Sample( g_sWrap, uv ).r;
			}
		#endif
		#if S_PROJECTED
			color.rgb = ToLinear( Project( ToGamma( color.rgb ), m.WorldPosition, m.Normal, i.vBakedColor.a ) );
		#endif
		bool covered = false;
		#if S_COVERED
			float2 above = float2( dot( m.WorldPosition, g_vCoverU ), dot( m.WorldPosition, g_vCoverV ) );
			float3 cover = g_tProjection.Sample( g_sWrap, above * g_flCoverScale ).rgb;
			covered = ProjectedAmount( above, dot( m.Normal, g_vCoverDirection ), i.vBakedColor.a ) >= 0;
			if ( covered )
			{
				color.rgb = ToLinear( cover );
				local.xy *= g_flCoverRelief;
				m.Normal = normalize( i.vTangentUWs * local.x + i.vTangentVWs * local.y + i.vNormalWs * local.z * side );
			}
		#endif

		// Skyrim lights in gamma space, where its vertex colors are applied.
		float3 baked = g_flTint == TintHair ? float3( 1, 1, 1 ) : i.vBakedColor.rgb;
		#if S_SPECIAL
			// Those of eyes are the normals that they reflect by.
			if ( g_flEye > 0.5 )
				baked = 1;
		#endif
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

		// Only for what's drawn over the surface, such as decals and screen space reflections.
		float glossiness = max( Animate( ChannelGlossiness, g_flGlossiness ), 1 );
		#if S_COVERED
			if ( covered )
				glossiness = g_flCoverGlossiness;
		#endif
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
			specular = Animate( ChannelSpecularColor, g_vSpecular ) * Animate( ChannelSpecularStrength, g_flSpecularStrength ) * highlights;

		float3 view = CalculatePositionToCameraDirWs( m.WorldPosition );
		Received received = NothingReceived( glossiness );
		float3 reflectionNormal = m.Normal;
		float4 inner = 0;
		#if S_COVERED
			received.Glint = covered ? g_flCoverGlint : 2;
			if ( covered )
			{
				reflection = 0;
				specular = g_vCoverSpecular * normal.a;
				emission = g_vCoverEmission;
			}
		#endif
		#if S_SPECIAL
			if ( g_flEye > 0.5 )
			{
				float3 around = i.vBakedColor.rgb * 2 - 1;
				reflectionNormal = normalize( i.vTangentUWs * around.x + i.vTangentVWs * around.y + i.vNormalWs * around.z );
			}
			received.Softness = max( g_flSoftness, 0 );
			received.HasStrands = g_flStrands > 0.5 && !covered;
			if ( received.HasStrands )
			{
				received.StrandNormal = normalize( m.Normal * 0.5 + i.vNormalWs * side );
				received.StrandTintedNormal = normalize( received.StrandNormal - i.vTangentUWs * 0.05 );
				// Only hair has the latter.
				received.StrandTint = g_flTint == TintHair ? lerp( 1, g_vTint, i.vBakedColor.g ) : 0;
			}
			if ( g_flInner > 0.5 && !covered )
			{
				float3 localView = float3( dot( view, i.vTangentUWs ), dot( view, i.vTangentVWs ), dot( view, i.vNormalWs * side ) );
				inner = LookInside( local, localView, uv, dot( m.Normal, view ), color.a );
				inner.rgb *= baked;
			}
		#endif
		return Shade( m, received, view, emission, specular, reflection, reflectionNormal, inner, covered );
	}
}

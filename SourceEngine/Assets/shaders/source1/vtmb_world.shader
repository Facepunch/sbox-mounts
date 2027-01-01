HEADER
{
	Description = "Vampire: The Masquerade - Bloodlines lightmapped world surface";
}

// Bloodlines draws the world with DX8 LightmappedGeneric in gamma space:
// pixel = ( base + cube * mask * tint ) * lightmap * 2, clamped to 1.
// The lightmap page stores Source's own gamma-space luxels, so the combine is done
// in gamma space and only the result is converted back to linear.
// F_UNLIT draws translucent UnlitGeneric layers (sky clouds) without the lightmap, with DX8's
// gamma-space blending approximated through their opacity.

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Bloodlines" );
	Feature( F_TRANSLUCENT, 0..1, "Bloodlines" );
	Feature( F_BLEND, 0..1, "Bloodlines" );
	Feature( F_ENVMAP, 0..1, "Bloodlines" );
	Feature( F_SELFILLUM, 0..1, "Bloodlines" );
	Feature( F_UNLIT, 0..1, "Bloodlines" );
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
	#define CUSTOM_MATERIAL_INPUTS
	#define S_UV2 1
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vBlend : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float flBlend : TEXCOORD14;
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.flBlend = v.vBlend.a;
		return FinalizeVertex( i );
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
	StaticCombo( S_BLEND, F_BLEND, Sys( ALL ) );
	StaticCombo( S_ENVMAP, F_ENVMAP, Sys( ALL ) );
	StaticCombo( S_SELFILLUM, F_SELFILLUM, Sys( ALL ) );
	StaticCombo( S_UNLIT, F_UNLIT, Sys( ALL ) );

	#define BLEND_MODE_ALREADY_SET
	#define CULL_MODE_ALREADY_SET
	#include "common/pixel.hlsl"

	#if S_TRANSLUCENT
		RenderState( BlendEnable, true );
		RenderState( SrcBlend, SRC_ALPHA );
		#if S_ADDITIVE_BLEND
			RenderState( DstBlend, ONE );
		#else
			RenderState( DstBlend, INV_SRC_ALPHA );
		#endif
	#endif
	BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

	SamplerState g_sColor < Attribute( "g_tColorSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sColor2 < Attribute( "g_tColor2Sampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sEnvMask < Attribute( "g_tEnvMaskSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sEnvCube < Attribute( "g_tEnvCubeSampler" ); Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
	SamplerState g_sLightmap < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( Color, Srgb, 8, "None", "_color", "Bloodlines", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( Color2, Srgb, 8, "None", "_color", "Bloodlines", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( Lightmap, Linear, 8, "None", "_color", "Bloodlines", Default4( 0.5, 0.5, 0.5, 1 ) );
	CreateInputTexture2D( EnvMask, Linear, 8, "None", "_mask", "Bloodlines", Default4( 1, 1, 1, 1 ) );
	CreateInputTextureCube( EnvCube, Srgb, 8, "None", "_cube", "Bloodlines", Default4( 0, 0, 0, 1 ) );

	Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tColor2 < Channel( RGBA, Box( Color2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tLightmap < Channel( RGBA, Box( Lightmap ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	Texture2D g_tEnvMask < Channel( RGBA, Box( EnvMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	CreateTextureCube( g_tEnvCube ) < Channel( RGBA, Box( EnvCube ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

	TextureAttribute( RepresentativeTexture, g_tColor );

	float3 g_vSourceBaseTransformU < Default3( 1, 0, 0 ); >;
	float3 g_vSourceBaseTransformV < Default3( 0, 1, 0 ); >;
	float3 g_vSourceBaseScroll < Default3( 0, 0, 1 ); >;
	float3 g_vSourceBase2TransformU < Default3( 1, 0, 0 ); >;
	float3 g_vSourceBase2TransformV < Default3( 0, 1, 0 ); >;
	float3 g_vSourceBase2Scroll < Default3( 0, 0, 1 ); >;
	float3 g_vVtmbColorTint < Default3( 1, 1, 1 ); >;
	float g_flVtmbAlpha < Default( 1 ); >;
	float g_flVtmbAlphaTestReference < Default( 0.5 ); >;
	// VTF channels without authored alpha may hold zero padding instead of opacity.
	float g_flVtmbBaseAlphaPresent < Default( 1 ); >;
	float g_flVtmbBase2AlphaPresent < Default( 1 ); >;
	float3 g_vSourceEnvMaskTransformU < Default3( 1, 0, 0 ); >;
	float3 g_vSourceEnvMaskTransformV < Default3( 0, 1, 0 ); >;
	float g_flVtmbHasEnvCube < Default( 0 ); >;
	float3 g_vVtmbEnvTint < Default3( 1, 1, 1 ); >;
	// 0 = unmasked, 1 = $envmapmask texture, 2 = inverted base alpha.
	int g_nVtmbEnvMask < Default( 0 ); >;
	// 1 for a $bumpmap material: DX8 adds its reflection in a separate pass after the lightmap (DrawWorldBumpedSpecularLighting).
	float g_flVtmbEnvSpecular < Default( 0 ); >;
	// $envmapcontrast on that pass: 0 keeps the reflection, 1 squares it.
	float g_flVtmbEnvContrast < Default( 0 ); >;
	// 1 corrects opacity so a dark layer over a brighter background composites as DX8's gamma-space blend did.
	float g_flVtmbGammaAlpha < Default( 0 ); >;
	// $nofog
	float g_flVtmbNoFog < Default( 0 ); >;
	// Set per object on the 3D skybox's props. Source draws the skybox before the world, so nothing in it covers the
	// world; built into one scene here, a sky layer such as hw_hub_1's cloud dome can sit between the camera and a
	// world sprite. Unlit layers on such objects take the far plane's depth so anything already drawn wins.
	float g_flVtmbSkybox < Attribute( "VtmbSkybox" ); Default( 0 ); >;

	struct VtmbPixelOutput
	{
		float4 vColor : SV_Target0;
		#if S_UNLIT && !S_MODE_DEPTH
			float flDepth : SV_Depth;
		#endif
	};

	// The depth of the far plane, nudged toward the camera, whichever way the projection maps depth.
	float FarDepth( float depth )
	{
		float4 nearPoint = mul( g_matViewToProjection, float4( 0, 0, -10, 1 ) );
		float4 farPoint = mul( g_matViewToProjection, float4( 0, 0, -10000, 1 ) );
		bool reversed = farPoint.z / farPoint.w < nearPoint.z / nearPoint.w;
		return reversed ? g_flViewportMinZ + 1e-6 : g_flViewportMaxZ - 1e-6;
	}

	float2 WorldUv( float2 uv, float3 rowU, float3 rowV, float3 scroll )
	{
		float3 coordinate = float3( uv, 1 );
		float2 offset = scroll.xy * g_flTime;
		offset += offset < 0 ? 1 - trunc( offset ) : 0;
		return float2( dot( coordinate, rowU ), dot( coordinate, rowV ) ) + frac( offset ) * scroll.z;
	}

	float3 ToGamma( float3 color ) { return pow( max( color, 0 ), 1.0 / 2.2 ); }
	float3 ToLinear( float3 color ) { return pow( max( color, 0 ), 2.2 ); }

	// The map's own lights are already in the lightmap; the mount spawns them without the transmissive
	// contribution so they light only models. Any other light (a flashlight, a muzzle flash) keeps the flag
	// and adds plain Lambert diffuse on top of the baked light.
	float3 AddedLight( BinnedLight light, float3 positionWs, float3 normalWs, float3 receiverNormalWs, float2 positionSs )
	{
		if ( !light.IsTransmissiveEnabled() || !light.IsDiffuseEnabled() )
			return float3( 0, 0, 0 );
		float3 ray = light.GetPosition() - positionWs;
		float distanceSq = dot( ray, ray );
		if ( distanceSq > light.RadiusSquared )
			return float3( 0, 0, 0 );
		float3 direction = ray * rsqrt( max( distanceSq, 0.0001 ) );
		float ndotl = saturate( dot( normalWs, direction ) );
		float cone = dot( direction, -light.GetDirection() ) - light.SpotLightInnerOuterConeCosines.y;
		if ( ndotl <= 0 || cone <= 0 )
			return float3( 0, 0, 0 );
		float3 color = light.Color;
		float mask = cone * light.SpotLightInnerOuterConeCosines.z;
		if ( light.HasLightCookie() )
		{
			float4 cookie = light.SampleLightCookie( light.GetCookieUV( positionWs ) );
			color *= cookie.rgb * cookie.a;
			mask = 1;
		}
		mask *= CalculateDistanceFalloff( distanceSq, light.LinearFalloff, light.QuadraticFalloff, light.FalloffBias, 1.0 );
		float shadow = 1;
		if ( light.HasDynamicShadows() )
		{
			if ( light.Type == LightType::LightTypePoint )
				shadow = ProjectedShadowCube::GetVisibility( light.ShadowMapIndex, positionWs, receiverNormalWs );
			else if ( light.Type == LightType::LightTypeSpot )
				shadow = ProjectedShadow::GetVisibility( light.ShadowMapIndex, positionWs, receiverNormalWs, positionSs );
		}
		return color * ndotl * mask * shadow;
	}

	float4 Shade( PixelInput i )
	{
		float2 uv = i.vTextureCoords.xy;
		float4 base = g_tColor.Sample( g_sColor, WorldUv( uv, g_vSourceBaseTransformU, g_vSourceBaseTransformV, g_vSourceBaseScroll ) );
		base.a = lerp( 1, base.a, g_flVtmbBaseAlphaPresent );
		#if S_BLEND
		{
			float4 base2 = g_tColor2.Sample( g_sColor2, WorldUv( uv, g_vSourceBase2TransformU, g_vSourceBase2TransformV, g_vSourceBase2Scroll ) );
			base2.a = lerp( 1, base2.a, g_flVtmbBase2AlphaPresent );
			base = lerp( base, base2, saturate( i.flBlend ) );
		}
		#endif

		float opacity = 1;
		#if S_TRANSLUCENT
			opacity = saturate( base.a * g_flVtmbAlpha );
			// Linear blending of a dark layer passes more background than DX8's gamma-space blend; for a black
			// layer the two match when 1 - a' = (1 - a)^2.2.
			opacity = lerp( opacity, 1 - pow( 1 - opacity, 2.2 ), g_flVtmbGammaAlpha );
		#endif
		#if S_ALPHA_TEST
			clip( base.a - g_flVtmbAlphaTestReference );
		#endif

		float3 normalWs = normalize( i.vNormalWs );
		#if S_RENDER_BACKFACES
			normalWs *= i.face ? 1 : -1;
		#endif

		#if S_MODE_DEPTH
			if ( DepthNormals::WantsDepthNormals() )
				return DepthNormals::Output( normalWs, 1, opacity );
			return float4( 0, 0, 0, opacity );
		#else
			float3 positionWs = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
			float3 albedo = ToGamma( base.rgb * g_vVtmbColorTint );
			#if !S_UNLIT
			{
				// Projected decals (infodecal, impacts) blend into the surface color before the lightmap, so they take the
				// baked light like Source's lightmapped decals do. The decal pass works in linear color.
				Material surface = Material::Init( i.vPositionWithOffsetWs.xyz, i.vPositionSs );
				surface.Albedo = base.rgb * g_vVtmbColorTint;
				surface.Normal = normalWs;
				Decals::Apply( surface.WorldPosition, surface );
				albedo = ToGamma( surface.Albedo );
			}
			#endif
			float3 specular = 0;
			#if S_ENVMAP
			{
				float3 view = CalculatePositionToCameraDirWs( positionWs );
				float3 mask = 1;
				if ( g_nVtmbEnvMask == 1 )
					mask = g_tEnvMask.Sample( g_sEnvMask, WorldUv( uv, g_vSourceEnvMaskTransformU, g_vSourceEnvMaskTransformV, float3( 0, 0, 1 ) ) ).rgb;
				else if ( g_nVtmbEnvMask == 2 )
					mask = 1 - base.a;
				float3 reflection = g_flVtmbHasEnvCube > 0.5
					? g_tEnvCube.Sample( g_sEnvCube, reflect( -view, normalWs ) ).rgb
					: EnvMap::From( positionWs, i.vPositionSs, normalWs, float2( 0, 0 ) );
				float3 cube = ToGamma( reflection );
				if ( g_flVtmbEnvSpecular > 0.5 )
					specular = lerp( cube, cube * cube, g_flVtmbEnvContrast ) * mask * g_vVtmbEnvTint;
				else
					albedo += cube * mask * g_vVtmbEnvTint;
			}
			#endif

			#if S_UNLIT
				float3 color = saturate( albedo );
			#else
				float3 lightmap = g_tLightmap.Sample( g_sLightmap, i.vTextureCoords.zw ).rgb;
				float3 color = saturate( albedo * lightmap * 2 );
			#endif
			color = saturate( color + specular );
			#if S_SELFILLUM
				color = lerp( color, ToGamma( base.rgb * g_vVtmbColorTint ), base.a );
			#endif

			float3 added = 0;
			#if !S_UNLIT
			{
				// Derivatives are only defined in uniform control flow: take the receiver normal before the loop.
				float3 receiverNormalWs = ComputeShadowReceiverNormal( i.vPositionWithOffsetWs.xyz );
				ClusterRange lights = Cluster::Query( ClusterItemType_Light, i.vPositionSs );
				ClusterForEach( lights )
					added += AddedLight( DynamicLightConstantByIndex( lights.Item ), positionWs, normalWs, receiverNormalWs, i.vPositionSs.xy );
			}
			#endif

			float4 output = float4( ToLinear( color ) + base.rgb * g_vVtmbColorTint * added, opacity );
			if ( DepthNormals::WantsDepthNormals() )
				return DepthNormals::Output( normalWs, 1, opacity );
			if ( g_bWireframeMode )
				return g_vWireframeColor;
			if ( g_bFogEnabled && g_flVtmbNoFog < 0.5 )
			{
				#if S_ADDITIVE_BLEND
					output.a *= Fog::Transmittance( positionWs, i.vPositionSs.xy );
				#else
					output.rgb = Fog::Apply( positionWs, i.vPositionSs.xy, output.rgb );
				#endif
			}
			return output;
		#endif
	}

	VtmbPixelOutput MainPs( PixelInput i )
	{
		VtmbPixelOutput o;
		o.vColor = Shade( i );
		#if S_UNLIT && !S_MODE_DEPTH
			o.flDepth = g_flVtmbSkybox > 0.5 ? FarDepth( i.vPositionSs.z ) : i.vPositionSs.z;
		#endif
		return o;
	}
}

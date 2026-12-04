HEADER
{
	Description = "Diesel map surface";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Transparency" );
	Feature( F_TRANSLUCENT, 0..1, "Transparency" );
	Feature( F_EFFECT_BLEND, 0..2( 0="Alpha", 1="Additive", 2="Multiply" ), "Effect blend" );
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
	#define CUSTOM_MATERIAL_INPUTS
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float4 vColor : COLOR0;
};

VS
{
	#include "common/vertex.hlsl"
	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vColor = v.vColor;
		return FinalizeVertex( i );
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_EFFECT_BLEND, F_EFFECT_BLEND, Sys( ALL ) );
	#if S_EFFECT_BLEND
		#define BLEND_MODE_ALREADY_SET
	#endif
	#define CULL_MODE_ALREADY_SET
	#include "common/pixel.hlsl"
	#if S_EFFECT_BLEND && !S_MODE_DEPTH
		RenderState( BlendEnable, true );
		RenderState( DepthWriteEnable, false );
		#if S_EFFECT_BLEND == 1
			RenderState( SrcBlend, SRC_ALPHA );
			RenderState( DstBlend, ONE );
		#else
			RenderState( SrcBlend, DEST_COLOR );
			RenderState( DstBlend, ZERO );
		#endif
	#endif
	#if S_RENDER_BACKFACES
		RenderState( CullMode, NONE );
	#else
		RenderState( CullMode, BACK );
	#endif

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	CreateInputTexture2D( Diffuse, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( Opacity, Linear, 8, "None", "_opacity", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tDiffuse < Channel( RGBA, Box( Diffuse ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
	Texture2D g_tOpacity < Channel( RGBA, Box( Opacity ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
	CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 0.5 ) );
	Texture2D g_tNormalMap < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
	CreateInputTexture2D( Emission, Srgb, 8, "None", "_emission", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tEmission < Channel( RGBA, Box( Emission ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
	float g_flEmissionStrength < Default1( 0 ); >;
	CreateInputTextureCube( Reflection, Srgb, 8, "", "", "Reflection", Default3( 0, 0, 0 ) );
	CreateTextureCube( g_tReflection ) < Channel( RGB, Box( Reflection ), Srgb ); OutputFormat( DXT1 ); SrgbRead( true ); >;
	SamplerState g_sReflection < Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
	float g_flHasReflection < Default1( 0 ); >;
	// Scene-wide sky hemisphere from PaydayEnvironmentLighting; unset means no sky term.
	float g_flEnvironmentSky < Attribute( "DieselEnvironmentSky" ); Default1( 0 ); >;
	float3 g_vEnvironmentSkyTop < Attribute( "DieselEnvironmentSkyTop" ); Default3( 0, 0, 0 ); >;
	float3 g_vEnvironmentSkyBottom < Attribute( "DieselEnvironmentSkyBottom" ); Default3( 0, 0, 0 ); >;
	float g_flReflectionMaxMip < Default1( 0 ); >;
	float g_flCubeFresnel < Default1( 0 ); >;
	float3 g_vReflectionFresnel < Default3( 0, 1, 1 ); >;
	CreateInputTexture2D( BlendDiffuse, Srgb, 8, "None", "_blend", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( BlendMask, Linear, 8, "None", "_blendmask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tBlendDiffuse < Channel( RGBA, Box( BlendDiffuse ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
	Texture2D g_tBlendMask < Channel( RGBA, Box( BlendMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
	float g_flGroundBlend < Default1( 0 ); >;
	float g_flBlendMaskInAlpha < Default1( 0 ); >;
	float g_flBlendTintSecond < Default1( 0 ); >;
	float g_flPixelTile < Default1( 0 ); >;
	float2 g_vPixelTileCells < Default2( 4, 4 ); >;
	CreateInputTexture2D( Detail, Srgb, 8, "None", "_detail", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tDetail < Channel( RGBA, Box( Detail ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
	float g_flDetailBlend < Default1( 0 ); >;
	float g_flEffect < Default1( 0 ); >;
	float g_flViewAngleFalloff < Default1( 0 ); >;
	float g_flFalloffExponent < Default1( 1 ); >;
	float g_flEffectIntensity < Default1( 1 ); >;
	float2 g_vDetailScroll < Default2( 0, 0 ); >;
	float g_flHasNormal < Default1( 0 ); >;
	float g_flNormalRA < Default1( 0 ); >;
	float g_flHasOpacity < Default1( 0 ); >;
	float g_flVertexColor < Default1( 0 ); >;
	float g_flBackdrop < Default1( 0 ); >;
	float g_flRoughness < Default1( 0.8 ); >;
	float g_flBlueMaskTint < Default1( 0 ); >;
	float3 g_vMaskTint < Default3( 1, 1, 1 ); >;
	float2 g_vDiffuseScroll < Default2( 0, 0 ); >;
	float2 g_vNormalScroll < Default2( 0, 0 ); >;
	float2 g_vEmissionScroll < Default2( 0, 0 ); >;
	float g_flAlphaReference < Default1( 0.5 ); >;
	float3 g_vTint < Default3( 1, 1, 1 ); >;

	// PIXEL_TILE repeats within the atlas cell at 10x frequency, inset 2% to prevent bleed.
	float2 DieselTileUv( float2 uv )
	{
		float2 direction = float2( uv.x >= 0 ? 1 : -1, uv.y >= 0 ? 1 : -1 );
		float2 cellSize = 1 / max( g_vPixelTileCells, float2( 1, 1 ) );
		return floor( uv / cellSize ) * cellSize
			+ (direction * frac( uv * direction * 10 / cellSize ) * cellSize - cellSize * 0.5) * 0.98 + cellSize * 0.5;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 surfaceUv = i.vTextureCoords.xy;
		float2 uvDx = ddx( surfaceUv );
		float2 uvDy = ddy( surfaceUv );
		if ( g_flPixelTile > 0.5 )
		{
			surfaceUv = DieselTileUv( surfaceUv );
			// Derivatives of the wrapped coordinates would select incorrect mips at seams.
			uvDx *= 10;
			uvDy *= 10;
		}
		// Wrap just the time offset: fract(UV) would break sampling derivatives at tile edges.
		float2 diffuseUv = surfaceUv + frac( g_flTime * g_vDiffuseScroll );
		float2 normalUv = surfaceUv + frac( g_flTime * g_vNormalScroll );
		float2 emissionUv = surfaceUv + frac( g_flTime * g_vEmissionScroll );
		float4 diffuse = g_tDiffuse.SampleGrad( g_sWrap, diffuseUv, uvDx, uvDy );
		if ( g_flGroundBlend > 0.5 )
		{
			float4 layer = g_tBlendDiffuse.SampleGrad( g_sWrap, surfaceUv, uvDx, uvDy );
			// Original shaders read layer0 alpha or the separate mask's GREEN channel.
			float4 maskTexture = g_tBlendMask.SampleGrad( g_sWrap, surfaceUv, uvDx, uvDy );
			float mask = g_flBlendMaskInAlpha > 0.5 ? layer.a : maskTexture.g;
			float blend = saturate( (mask - i.vColor.a) * 15 );
			if ( g_flBlendTintSecond > 0.5 )
			{
				// Encoded layer: G = intensity, B = vertex-tint weight, R = gloss.
				if ( g_flBlendMaskInAlpha > 0.5 )
					layer = float4( layer.g * lerp( float3( 1, 1, 1 ), i.vColor.rgb, layer.b ), layer.r );
				else
					layer.rgb *= lerp( i.vColor.rgb, float3( 1, 1, 1 ), maskTexture.r );
			}
			diffuse = lerp( diffuse, layer, blend );
		}
		if ( g_flBlueMaskTint > 0.5 )
		{
			// Replace blue-only pigment while retaining neutral wear and surface detail.
			float mask = max( diffuse.b - max( diffuse.r, diffuse.g ), 0 );
			diffuse.rgb = diffuse.rgb - float3( 0, 0, mask ) + mask * g_vMaskTint;
		}
		float opacity = g_flHasOpacity > 0.5 ? Tex2DS( g_tOpacity, g_sWrap, i.vTextureCoords.xy ).r : diffuse.a;
		#if S_ALPHA_TEST
			clip( opacity - g_flAlphaReference );
		#endif

		if ( g_flEffect > 0.5 )
		{
			float3 color = diffuse.rgb * g_vTint;
			if ( g_flDetailBlend > 0.5 )
			{
				float3 detail = Tex2DS( g_tDetail, g_sWrap, i.vTextureCoords.xy + frac( g_flTime * g_vDetailScroll ) ).rgb;
				color = g_flDetailBlend < 1.5 ? color + detail : color * detail;
			}
			if ( g_flVertexColor > 0.5 )
			{
				color *= i.vColor.rgb;
				opacity *= i.vColor.a;
			}
			color *= g_flEffectIntensity;
			if ( g_flViewAngleFalloff > 0.5 && g_flFalloffExponent > 0 )
			{
				float3 view = normalize( g_vCameraPositionWs - ( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz ) );
				// Two-sided glow cards fade symmetrically; exponent zero means no fade.
				float facing = saturate( abs( dot( normalize( i.vNormalWs ), view ) ) );
				opacity *= pow( facing, g_flFalloffExponent );
			}
			#if S_EFFECT_BLEND == 2
				// White is neutral for framebuffer multiplication.
				return float4( lerp( float3( 1, 1, 1 ), color, saturate( opacity ) ), 1 );
			#else
				return float4( color, opacity );
			#endif
		}

		Material m = Material::Init();
		m.Albedo = diffuse.rgb * g_vTint;
		if ( g_flGroundBlend > 0.5 ? g_flBlendTintSecond < 0.5 : g_flVertexColor > 0.5 ) m.Albedo *= i.vColor.rgb;
		// Self-illumination masks modulate surface colour.
		m.Emission = g_flEmissionStrength > 0 ? m.Albedo * Tex2DS( g_tEmission, g_sWrap, emissionUv ).rgb * g_flEmissionStrength : float3( 0, 0, 0 );
		// Backdrops are already lit; surface shading introduces shadows and seams.
		if ( g_flBackdrop > 0.5 )
			return float4( m.Albedo + m.Emission, S_TRANSLUCENT ? opacity : 1 );
		m.Normal = normalize( i.vNormalWs );
		if ( g_flHasNormal > 0.5 )
		{
			float4 packed = g_tNormalMap.SampleGrad( g_sWrap, normalUv, uvDx, uvDy );
			float3 normalTs = packed.rgb * 2 - 1;
			if ( g_flNormalRA > 0.5 )
			{
				normalTs.xy = packed.ra * 2 - 1;
				normalTs.z = sqrt( saturate( 1 - dot( normalTs.xy, normalTs.xy ) ) );
			}
			m.Normal = TransformNormal( normalize( normalTs ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		}
		#if S_RENDER_BACKFACES
			m.Normal *= i.face ? 1 : -1;
		#endif
		// Interpolate sky by world normal Z, excluding baked-light ambient_scale.
		// Carry the already-lit term through emission.
		if ( g_flEnvironmentSky > 0.5 )
			m.Emission += m.Albedo * lerp( g_vEnvironmentSkyBottom, g_vEnvironmentSkyTop, saturate( m.Normal.z * 0.5 + 0.5 ) );
		if ( g_flHasReflection > 0.5 )
		{
			float3 view = normalize( g_vCameraPositionWs - (i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz) );
			float3 reflected = reflect( -view, m.Normal );
			// Undo Coordinates.Position's rotation for world probes in original DDS face order.
			float3 dieselDirection = float3( -reflected.y, reflected.x, reflected.z );
			float mask = saturate( diffuse.a );
			float3 environment = g_tReflection.SampleLevel( g_sReflection, dieselDirection, (1 - mask) * g_flReflectionMaxMip ).rgb;
			float fresnel = 1;
			if ( g_flCubeFresnel > 0.5 )
			{
				float grazing = max( 0.0001, 1 - saturate( dot( view, m.Normal ) ) );
				fresnel = clamp( lerp( g_vReflectionFresnel.x, 1, pow( grazing, g_vReflectionFresnel.y ) ), 0, g_vReflectionFresnel.z );
			}
			// Approximate the reflection pass: preserve opacity; diffuse alpha controls weight/mip.
			m.Emission += environment * mask * fresnel;
		}
		m.Roughness = g_flRoughness;
		m.Metalness = 0;
		m.AmbientOcclusion = 1;
		m.TintMask = 1;
		m.Opacity = S_TRANSLUCENT ? opacity : 1;
		m.WorldTangentU = i.vTangentUWs;
		m.WorldTangentV = i.vTangentVWs;
		m.TextureCoords = i.vTextureCoords.xy;
		return ShadingModelStandard::Shade( i, m );
	}
}

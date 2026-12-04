HEADER
{
	Description = "Creation Engine unlit effect";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Translucent" );
	Feature( F_TRANSLUCENT, 0..1, "Translucent" );
	Feature( F_ANIMATED, 0..1, "Animation" );
	Feature( F_MULTIPLY, 0..1, "Translucent" );
	Feature( F_LIT, 0..1, "Lighting" );
	FeatureRule( Allow1( F_ALPHA_TEST, F_TRANSLUCENT ), "Blending and alpha testing are exclusive" );
	FeatureRule( Requires1( F_ADDITIVE_BLEND, F_TRANSLUCENT ), "Additive requires translucency" );
	FeatureRule( Requires1( F_MULTIPLY, F_TRANSLUCENT ), "Multiply requires translucency" );
	FeatureRule( Allow1( F_MULTIPLY, F_ADDITIVE_BLEND ), "Only one blend mode" );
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
		i.vPositionPs.z *= 1 + g_flDecal * 0.0005;
		return i;
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
	StaticCombo( S_MULTIPLY, F_MULTIPLY, Sys( ALL ) );
	StaticCombo( S_LIT, F_LIT, Sys( ALL ) );

	#define BLEND_MODE_ALREADY_SET
	#include "common/pixel.hlsl"
	#include "common/classes/Depth.hlsl"
	#include "creation/animation.hlsl"
	#include "creation/shading.hlsl"

	#if S_TRANSLUCENT
		RenderState( BlendEnable, true );
		#if S_MULTIPLY
			RenderState( SrcBlend, ZERO );
			RenderState( DstBlend, SRC_COLOR );
		#elif S_ADDITIVE_BLEND
			RenderState( SrcBlend, SRC_ALPHA );
			RenderState( DstBlend, ONE );
		#else
			RenderState( SrcBlend, SRC_ALPHA );
			RenderState( DstBlend, INV_SRC_ALPHA );
		#endif
		RenderState( ColorWriteEnable0, RGB );
	#elif S_ALPHA_TEST
		RenderState( AlphaToCoverageEnable, true );
	#endif

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sClamp < Filter( LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Material,10/10", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( PaletteMap, Srgb, 8, "None", "_color", "Material,10/20", Default4( 1, 1, 1, 1 ) );
	// The palette is indexed by the colors as they're stored, which says nothing about which mip to use.
	Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	Texture2D g_tPalette < Channel( RGBA, Box( PaletteMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float g_flAlpha < Default( 1 ); >;
	float g_flAlphaClip < Default( 0 ); >;
	float3 g_vTint < Default3( 1, 1, 1 ); >;
	float g_flBrightness < Default( 1 ); >;
	float g_flPaletteColor < Default( 0 ); >;
	float g_flPaletteAlpha < Default( 0 ); >;
	float g_flUseFalloff < Default( 0 ); >;
	float4 g_vFalloff < Default4( 1, 0, 1, 1 ); >;
	// How quickly it fades towards what's behind it, in inches of depth.
	float g_flFade < Default( 0 ); >;

	#if S_LIT
		float g_flLit < Default( 1 ); >;
		// What a worldspace's weather lights effects with, in gamma space. The sun stands in for it elsewhere.
		float3 EffectLight < Attribute( "CreationEffectLight" ); Default3( 0, 0, 0 ); >;
		bool HasEffectLight < Attribute( "HasCreationEffectLight" ); Default( 0 ); >;

		// How many other lights the game counts. Those are picked for all of an effect, but the strongest are close to that.
		static const int MaxLights = 4;

		// What reaches an effect from all around it.
		float3 LightAround( float3 position, float4 screen )
		{
			float3 strongest[MaxLights];
			float strengths[MaxLights];
			int slot;
			for ( slot = 0; slot < MaxLights; slot++ )
			{
				strongest[slot] = 0;
				strengths[slot] = 0;
			}

			uint count = Light::Count( screen );
			for ( uint index = 0; index < count; index++ )
			{
				Light light = Light::From( position, screen, index, float2( 0, 0 ), float3( 0, 0, 1 ) );
				if ( light.Attenuation <= 0 || light.LightData.Type == LightType::LightTypeDirectional )
					continue;

				float3 color = ToGamma( light.Color ) * Attenuation( position, light );
				float strength = dot( color, 1 );
				int weakest = 0;
				for ( slot = 1; slot < MaxLights; slot++ )
				{
					if ( strengths[slot] < strengths[weakest] )
						weakest = slot;
				}
				if ( strength > strengths[weakest] )
				{
					strongest[weakest] = color;
					strengths[weakest] = strength;
				}
			}

			float3 sum = 0;
			if ( HasEffectLight )
				sum = EffectLight;
			else if ( g_DirectionalLightEnabled )
				sum = ToGamma( g_DirectionalLightColor.rgb );
			for ( slot = 0; slot < MaxLights; slot++ )
				sum += strongest[slot];
			return sum;
		}
	#endif

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float3 world = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
		float2 uv = AnimateTexCoord( i.vTextureCoords.xy );
		float4 tint = float4( Animate( ChannelEmissiveColor, g_vTint ), Animate( ChannelAlpha, g_flAlpha ) ) * i.vBakedColor;
		float4 base = g_tColor.Sample( g_sWrap, uv );

		if ( g_flUseFalloff > 0.5 )
		{
			float facing = abs( dot( normalize( i.vNormalWs ), normalize( g_vCameraPositionWs - world ) ) );
			float4 falloff = float4(
				Animate( ChannelFalloffStart, g_vFalloff.x ), Animate( ChannelFalloffStop, g_vFalloff.y ),
				Animate( ChannelFalloffStartOpacity, g_vFalloff.z ), Animate( ChannelFalloffStopOpacity, g_vFalloff.w ) );
			float range = falloff.y - falloff.x;
			float amount = abs( range ) > 0.0001 ? saturate( (facing - falloff.x) / range ) : step( falloff.x, facing );
			amount = amount * amount * (3 - 2 * amount);
			tint.a *= saturate( lerp( falloff.z, falloff.w, amount ) );
		}

		#if S_TRANSLUCENT && !S_MODE_DEPTH
			if ( g_flFade > 0 )
			{
				float depth = Depth::GetLinear( i.vPositionSs.xy ) - Depth::Linearize( i.vPositionSs.z, i.vPositionSs.xy );
				float fade = saturate( depth * g_flFade );
				clip( base.a * tint.a * fade - 0.003 );
				tint.a *= fade;
			}
		#endif

		float4 color = base * tint;

		if ( g_flPaletteColor > 0.5 )
			color.rgb = g_tPalette.SampleLevel( g_sClamp, float2( base.g, tint.r ), 0 ).rgb;
		if ( g_flPaletteAlpha > 0.5 )
			color.a = g_tPalette.SampleLevel( g_sClamp, float2( base.a, tint.a ), 0 ).a;

		// Brightness is in gamma space as well.
		color.rgb *= Animate( ChannelEmissiveMultiple, g_flBrightness );
		#if S_LIT && !S_MODE_DEPTH
			color.rgb *= lerp( 1, LightAround( world, i.vPositionSs ), g_flLit );
		#endif
		color.rgb = ToLinear( color.rgb ) * i.vVertexColor.rgb;
		color.a *= i.vVertexColor.a;

		#if S_ALPHA_TEST
			color.a = AdjustOpacityForAlphaToCoverage( AnimateAlphaTest( color.a ), g_flAlphaTestReference, g_flAntiAliasedEdgeStrength, uv, float2( 1, 1 ) );
			clip( color.a - 0.000001 );
		#elif S_TRANSLUCENT
			clip( color.a - Animate( ChannelAlphaThreshold, g_flAlphaClip ) );
		#else
			color.a = 1;
		#endif

		#if S_MODE_DEPTH
			return float4( 0, 0, 0, color.a );
		#else
			if ( g_bFogEnabled )
			{
				#if S_MULTIPLY
					color.rgb = lerp( float3( 1, 1, 1 ), color.rgb, Fog::Transmittance( world, i.vPositionSs.xy ) );
				#elif S_ADDITIVE_BLEND
					color.rgb *= Fog::Transmittance( world, i.vPositionSs.xy );
				#else
					color.rgb = Fog::Apply( world, i.vPositionSs.xy, color.rgb );
				#endif
			}
			return color;
		#endif
	}
}

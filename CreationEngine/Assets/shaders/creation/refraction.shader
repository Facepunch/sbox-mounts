HEADER
{
	Description = "Creation Engine refraction";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ANIMATED, 0..1, "Animation" );
}

MODES
{
	Forward();
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	#define CUSTOM_MATERIAL_INPUTS
	#define S_TRANSLUCENT 1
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

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vBakedColor = v.vColor;
		return FinalizeVertex( i );
	}
}

PS
{
	#define DEPTH_STATE_ALREADY_SET
	#define BLEND_MODE_ALREADY_SET
	#include "common/pixel.hlsl"
	#include "common/classes/Depth.hlsl"
	#include "creation/animation.hlsl"

	BoolAttribute( bWantsFBCopyTexture, true );
	RenderState( DepthEnable, true );
	RenderState( DepthFunc, GREATER_EQUAL );
	RenderState( DepthWriteEnable, false );
	// Only changes what's drawn, as the copy of what's behind doesn't have the flames that this often surrounds.
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, SRC_ALPHA );
	RenderState( ColorWriteEnable0, RGB );

	SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sClamp < Filter( LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Material,10/10", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	Texture2D g_tFrame < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;

	float g_flAlpha < Default( 1 ); >;
	float g_flRefraction < Default( 0 ); >;
	// That of fire only goes by so much of the slope.
	float g_flMaxSlope < Default( 1 ); >;

	// How far the steepest slope moves what's behind, as a part of the screen.
	static const float MaxOffset = 0.045;
	// It moves less from far away, going by the depth in inches.
	static const float DepthScale = 1 / (750 * 0.5625);
	static const float DepthBias = 0.8;
	// What's sampled near the edges is moved toward the middle, by as much as there is of it.
	static const float Edge = 0.15;
	static const float EdgeScale = 0.78;

	float2 Squeeze( float2 uv, float amount )
	{
		float2 inner = clamp( uv, Edge, 1 - Edge );
		return lerp( uv, inner + (uv - inner) * EdgeScale, saturate( amount ) );
	}

	float3 SampleFrame( float2 uv )
	{
		return g_tFrame.SampleLevel( g_sClamp, saturate( uv ) * g_vFrameBufferCopyInvSizeAndUvScale.zw, 0 ).rgb;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = AnimateTexCoord( i.vTextureCoords.xy );
		// The game takes the slope as if it were the screen's.
		float2 slope = clamp( g_tNormal.Sample( g_sWrap, uv ).xy * 2 - 1, -g_flMaxSlope, g_flMaxSlope );

		float strength = Animate( ChannelRefractionStrength, g_flRefraction ) * Animate( ChannelAlpha, g_flAlpha ) * i.vBakedColor.a * i.vVertexColor.a;
		float2 position = i.vPositionSs.xy;
		float depth = Depth::Linearize( i.vPositionSs.z, position );
		float2 offset = float2( -slope.x, slope.y ) * strength * MaxOffset / max( depth * DepthScale + DepthBias, 1 );
		float2 movedUv = Squeeze( CalculateViewportUv( position ) + offset, strength );

		// What's in front isn't seen through this.
		clip( Depth::GetLinear( movedUv * g_vViewportSize.xy ) - depth );

		float3 behind = max( SampleFrame( CalculateViewportUv( position ) ), 0 );
		float3 moved = max( SampleFrame( movedUv ), 0 );

		// As much as possible is kept, and then the rest is added. The difference alone could go below zero.
		float3 ratio = moved / max( behind, 0.0001 );
		float kept = saturate( min( ratio.r, min( ratio.g, ratio.b ) ) );
		return float4( max( moved - behind * kept, 0 ), kept );
	}
}

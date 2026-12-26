// HEADER: Description = "Warframe effect";

// For what glows, fades or flows instead of being lit. The same material works for models, and for lines and trails, whose
// vertices are in world space. The engine's own set the attribute SamplerIndex to the sampler they use, and their texture
// coordinates go along them in y. A ribbon that the mount makes sets it to 0. Its texture coordinates go along it in x, and
// the second ones have how far a point is along it in x, from 0 at the front.

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Mode( Forward );

#define S_TRANSLUCENT 1

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	// The colours of the vertices are masks. Lines have none.
	float4 vMask : TEXCOORD8;
};

// Only set for lines.
int g_nLineSampler < Attribute( "SamplerIndex" ); Default( -1 ); >;
// The texture of a beam goes along it in y instead of x.
float g_flLineAlongY < Default( 0 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

// 0 = none, 1 = scale, 2 = move along the normal. In the axes of the engine.
float g_flVertexEffect < Default( 0 ); >;
float g_flVertexFade < Default( 1 ); >;
float g_flVertexUseGreen < Default( 0 ); >;
float3 g_vVertexFrom < Default3( 0, 0, 0 ); >;
float3 g_vVertexTo < Default3( 1, 1, 1 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o;
	if ( g_nLineSampler >= 0 )
	{
		o = (PixelInput)0;
		o.vPositionWs = v.vPositionOs - g_vHighPrecisionLightingOffsetWs.xyz;
		o.vPositionPs = Position3WsToPs( v.vPositionOs );
		o.vNormalWs = v.vNormalOs.xyz;
		bool isEngineLine = g_nLineSampler > 0;
		float2 uv = isEngineLine ? v.vTexCoord.yx : v.vTexCoord.xy;
		o.vTextureCoords = float4( g_flLineAlongY > 0.5 ? uv.yx : uv, isEngineLine ? uv : v.vTexCoord2.xy );
		o.vVertexColor = float4( SrgbGammaToLinear( v.vColor.rgb ), v.vColor.a );
		o.vMask = 1;
		return o;
	}

	float amount = g_flVertexUseGreen > 0.5 ? v.vColor.g : 1;
	float3 change = lerp( g_vVertexFrom, g_vVertexTo, g_flVertexFade );
	if ( g_flVertexEffect > 1.5 ) v.vPositionOs += normalize( v.vNormalOs.xyz ) * change * amount;
	else if ( g_flVertexEffect > 0.5 ) v.vPositionOs *= lerp( 1, change, amount );
	o = FinalizeVertex( ProcessVertex( v ) );
	o.vMask = v.vColor;
	return o;
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
// What it adds and how much of the background it covers are separate, so this does for all ways of blending.
#define BLEND_MODE_ALREADY_SET
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( SrcBlendAlpha, ONE );
RenderState( DstBlendAlpha, INV_SRC_ALPHA );
#include "sbox/pixel.slangh"
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sClamp < Filter( LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( DataMap, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tFirst < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tSecond < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tThird < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tRipple < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tFresnelRamp < Channel( RGBA, Box( DataMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tColorRamp < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

// Which channel holds the picture. All zero uses the colours as they are.
float4 g_vFirstChannel < Default4( 0, 0, 0, 0 ); >;
float4 g_vSecondChannel < Default4( 0, 0, 0, 0 ); >;
float4 g_vThirdChannel < Default4( 0, 0, 0, 0 ); >;
// Scale in xy and offset in zw, then movement per second
float4 g_vFirstUv < Default4( 1, 1, 0, 0 ); >;
float4 g_vSecondUv < Default4( 1, 1, 0, 0 ); >;
float4 g_vThirdUv < Default4( 1, 1, 0, 0 ); >;
float4 g_vPan < Default4( 0, 0, 0, 0 ); >;
float4 g_vPanThird < Default4( 0, 0, 0, 0 ); >;
float g_flTimeScale < Default( 1 ); >;
float g_flCustomTime < Default( 0 ); >;
// Movement in xy and scale in zw, then how far it moves the textures, for the first and the second
float4 g_vRippleUv < Default4( 0, 0, 1, 1 ); >;
float4 g_vRippleAmount < Default4( 0, 0, 0, 0 ); >;
// 0 = only the first, 1 = add, 2 = multiply, 3 = add two and multiply by the third, 4 = add three
float g_flCombine < Default( 0 ); >;
float3 g_vStrengths < Default3( 1, 1, 1 ); >;

// 0 = as the texture, 1 = from low to high by brightness, 2 = from a texture by brightness
float g_flColorMode < Default( 0 ); >;
float3 g_vLowColor < Default3( 0, 0, 0 ); >;
float3 g_vHighColor < Default3( 1, 1, 1 ); >;
float g_flColorRampY < Default( 0 ); >;
float3 g_vTint < Default3( 1, 1, 1 ); >;
float g_flBrightness < Default( 1 ); >;
// 0 = brightness, 1 = the alpha of the texture
float g_flAlphaFromTexture < Default( 0 ); >;
float g_flAlphaScale < Default( 1 ); >;
// How much of the background it hides: 0 = only adds light
float g_flCover < Default( 0 ); >;
float g_flFade < Default( 1 ); >;

float g_flUseRedMask < Default( 0 ); >;
float g_flBlueThreshold < Default( 1 ); >;
// 0 = none, 1 = fades at the silhouette, 2 = fades where it faces the camera
float g_flFresnel < Default( 0 ); >;
float g_flFresnelPower < Default( 1 ); >;
// 0 = none, 1 = a texture shades it from the silhouette to the middle. Then its scale, offset and least strength.
float4 g_vFresnelRamp < Default4( 0, 1, 0, 0 ); >;
// 0 = none, 1 = fades close to what is behind it, 2 = shows only there. Then the hardness per metre and the bias.
float3 g_vSoftClip < Default3( 0, 1, 0 ); >;
// How much light touching something adds, and how close it has to be.
float2 g_vSoftClipGlow < Default2( 0, 1 ); >;
// Metres from the camera where it starts to show, and where it shows fully
float2 g_vDistanceFade < Default2( 0, 0 ); >;
float g_flClipThreshold < Default( 0 ); >;
float2 g_vSmoothThreshold < Default2( -1, 0 ); >;
// Fades at the edges of the texture coordinates
float2 g_vEdgeFade < Default2( 0, 0 ); >;
// For trails: extra light at the front and how fast it ends, and the part of the length over which it fades in
float2 g_vFrontGlow < Default2( 0, 1 ); >;
float g_flLeadIn < Default( 0 ); >;

static const float InchesPerMeter = 39.37008;

float4 Read( Texture2D source, float4 channel, float2 uv )
{
	float4 value = source.Sample( g_sWrap, uv );
	return any( channel > 0 ) ? float4( dot( value, channel ).xxx, value.a ) : value;
}

float BrightestOf( float3 color ) { return max( color.r, max( color.g, color.b ) ); }

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float along = i.vTextureCoords.z;
	float time = g_flTime * g_flTimeScale + g_flCustomTime;
	float3 position = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;

	float2 ripple = 0;
	if ( any( g_vRippleAmount != 0 ) ) ripple = g_tRipple.Sample( g_sWrap, uv * g_vRippleUv.zw + frac( g_vRippleUv.xy * time ) ).rg * 2 - 1;
	float4 color = Read( g_tFirst, g_vFirstChannel, uv * g_vFirstUv.xy + g_vFirstUv.zw + frac( g_vPan.xy * time ) + ripple * g_vRippleAmount.xy ) * g_vStrengths.x;
	if ( g_flCombine > 0.5 )
	{
		float4 second = Read( g_tSecond, g_vSecondChannel, uv * g_vSecondUv.xy + g_vSecondUv.zw + frac( g_vPan.zw * time ) + ripple * g_vRippleAmount.zw ) * g_vStrengths.y;
		color = g_flCombine > 1.5 && g_flCombine < 2.5 ? color * second : color + second;
	}
	if ( g_flCombine > 2.5 )
	{
		float4 third = Read( g_tThird, g_vThirdChannel, uv * g_vThirdUv.xy + g_vThirdUv.zw + frac( g_vPanThird.xy * time ) ) * g_vStrengths.z;
		color = g_flCombine > 3.5 ? color + third : color * third;
	}

	float mask = g_flFade;
	if ( g_flUseRedMask > 0.5 ) mask *= i.vMask.r;
	clip( g_flBlueThreshold - i.vMask.b + 0.004 );
	if ( g_flFresnel > 0.5 || g_vFresnelRamp.x > 0.5 )
	{
		float facing = abs( dot( normalize( i.vNormalWs ), normalize( g_vCameraPositionWs - position ) ) );
		float fresnel = pow( max( facing, 0.0001 ), g_flFresnelPower );
		if ( g_flFresnel > 0.5 ) mask *= g_flFresnel > 1.5 ? 1 - fresnel : fresnel;
		if ( g_vFresnelRamp.x > 0.5 ) mask *= saturate( g_tFresnelRamp.Sample( g_sClamp, float2( facing * g_vFresnelRamp.y + g_vFresnelRamp.z, 0.5 ) ).r + g_vFresnelRamp.w );
	}

	float glow = 0;
	if ( g_vSoftClip.x > 0.5 )
	{
		float3 view = position - g_vCameraPositionWs;
		float behind = dot( Depth::GetWorldPosition( i.vPositionSs.xy ) - position, normalize( view ) ) / InchesPerMeter;
		// Nothing is behind it in the sky, where there is no position.
		bool isSky = Depth::GetNormalized( i.vPositionSs.xy ) <= 0.0000001;
		float soft = isSky ? 1 : saturate( (behind - g_vSoftClip.z) * g_vSoftClip.y );
		glow = g_vSoftClipGlow.x * pow( 1 - soft, max( g_vSoftClipGlow.y, 0.01 ) );
		// The glow is where the rest fades, so it makes up for that.
		mask *= max( g_vSoftClip.x > 1.5 ? 1 - soft : soft, saturate( glow ) );
	}
	if ( g_vDistanceFade.y > g_vDistanceFade.x ) mask *= saturate( (distance( position, g_vCameraPositionWs ) / InchesPerMeter - g_vDistanceFade.x) / (g_vDistanceFade.y - g_vDistanceFade.x) );

	float2 edge = saturate( 4 * uv * (1 - uv) );
	mask *= lerp( 1, edge.x, g_vEdgeFade.x ) * lerp( 1, edge.y, g_vEdgeFade.y );
	if ( g_flLeadIn > 0 ) mask *= saturate( along / g_flLeadIn );

	color.rgb += glow;
	float brightness = BrightestOf( color.rgb );
	clip( brightness - g_flClipThreshold );
	mask *= smoothstep( g_vSmoothThreshold.x, g_vSmoothThreshold.y, brightness );

	// Without a texture's own alpha, dark parts let the background through.
	float amount = g_flAlphaFromTexture > 0.5 ? saturate( color.a ) : brightness;
	float alpha = saturate( amount * g_flAlphaScale );
	float3 light = color.rgb;
	if ( g_flColorMode > 1.5 ) light = g_tColorRamp.Sample( g_sClamp, float2( saturate( brightness ), g_flColorRampY ) ).rgb * amount;
	else if ( g_flColorMode > 0.5 ) light = lerp( g_vLowColor, g_vHighColor, saturate( brightness ) ) * amount;
	else if ( g_flAlphaFromTexture > 0.5 ) light *= amount;
	light *= g_vTint * g_flBrightness * (1 + g_vFrontGlow.x * pow( saturate( 1 - along ), g_vFrontGlow.y ));

	light *= i.vVertexColor.rgb * i.vVertexColor.a * mask;
	alpha *= i.vVertexColor.a * mask * g_flCover;
	light *= Fog::Transmittance( position, i.vPositionSs.xy, 1 );
	light += Fog::Apply( position, i.vPositionSs.xy, 0, 1 ) * alpha;
	return float4( light, alpha );
}
#endif

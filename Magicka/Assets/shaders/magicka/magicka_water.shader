// Magicka two-sided animated water surface with refraction and depth tint (Borealis Slang standalone module).

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"

#define S_TRANSLUCENT 1
#define S_RENDER_BACKFACES 1
#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	return FinalizeVertex( i );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#define DEPTH_STATE_ALREADY_SET 1
#define BLEND_MODE_ALREADY_SET 1
#include "sbox/pixel.slangh"
#include "sbox/classes/depth.slangh"

BoolAttribute( bWantsFBCopyTexture, true );

RenderState( CullMode, NONE );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( BlendOp, ADD );

SamplerState g_sWaterWrap < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;
Texture2D g_tFrameBufferCopy < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;

CreateInputTexture2D( WaterNormal, Linear, 8, "NormalizeNormals", "_normal", ",0/,0/0", Default3( 0.5, 0.5, 1.0 ) );
Texture2D g_tWaterNormal < Channel( RGBA, Box( WaterNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

float3 g_vBottomColor < Default3( 0.14, 0.44, 0.58 ); >;
float3 g_vDeepBottomColor < Default3( 0.04, 0.16, 0.28 ); >;
float2 g_vWaveSpeed0 < Default2( 0.03, 0.02 ); >;
float2 g_vWaveSpeed1 < Default2( -0.02, 0.035 ); >;
float g_flWaveStrength < Default1( 0.45 ); >;
float g_flReflectiveness < Default1( 0.75 ); >;
float g_flHasNormalMap < Default1( 0.0 ); >;
float g_flSpecAmount < Default1( 0.8 ); >;
float g_flSpecPower < Default1( 48.0 ); >;

float3 SampleScene( float2 vPositionSs )
{
	float2 uv = CalculateViewportUv( vPositionSs ) * g_vFrameBufferCopyInvSizeAndUvScale.zw;
	return g_tFrameBufferCopy.SampleLevel( g_sTrilinearMirror, uv, 0 ).rgb;
}

float3 ComputeWaveNormalTs( float2 worldUv )
{
	float2 speed0 = length( g_vWaveSpeed0 ) > 0.0001 ? g_vWaveSpeed0 * 0.25 : float2( 0.035, 0.02 );
	float2 speed1 = length( g_vWaveSpeed1 ) > 0.0001 ? g_vWaveSpeed1 * 0.25 : float2( -0.025, 0.04 );

	if ( g_flHasNormalMap > 0.5 )
	{
		float3 n0 = Tex2DS( g_tWaterNormal, g_sWaterWrap, worldUv + g_flTime * speed0 ).rgb * 2.0 - 1.0;
		float3 n1 = Tex2DS( g_tWaterNormal, g_sWaterWrap, worldUv * 1.63 + g_flTime * speed1 ).rgb * 2.0 - 1.0;
		float3 blended = float3( ( n0.xy + n1.xy ) * g_flWaveStrength, 1.0 );
		return normalize( blended );
	}

	// Clean procedural ripple fallback when a level's liquid omits WaterNormalMap.
	float t = g_flTime;
	float2 p0 = worldUv * 6.2831853 + t * speed0 * 14.0;
	float2 p1 = worldUv * 10.3 + t * speed1 * 18.0;
	float dx = ( cos( p0.x + sin( p0.y ) ) * 0.5 + cos( p1.x - p1.y ) * 0.35 ) * 0.14 * g_flWaveStrength;
	float dy = ( sin( p0.y + cos( p0.x ) ) * 0.5 - sin( p1.x + p1.y ) * 0.35 ) * 0.14 * g_flWaveStrength;
	return normalize( float3( dx, dy, 1.0 ) );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 worldPos = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
	float2 worldUv = worldPos.xy * 0.0065;

	float3 baseNormal = normalize( i.vNormalWs );
	if ( !i.face )
		baseNormal = -baseNormal;

	// Build a stable tangent basis on the water plane so ripples align cleanly regardless of mesh tangents.
	float3 tangent = abs( baseNormal.z ) < 0.99 ? normalize( cross( float3( 0, 0, 1 ), baseNormal ) ) : float3( 1, 0, 0 );
	float3 bitangent = normalize( cross( baseNormal, tangent ) );

	float3 tsNormal = ComputeWaveNormalTs( worldUv );
	float3 normalWs = normalize( tangent * tsNormal.x + bitangent * tsNormal.y + baseNormal * tsNormal.z );

	float3 viewDir = normalize( -i.vPositionWithOffsetWs.xyz );
	float ndotv = saturate( dot( normalWs, viewDir ) );

	// Linear depth of the water surface vs opaque geometry behind it (in inches).
	float surfaceDepth = Depth::Linearize( Depth::Normalize( i.vPositionSs.z ), i.vPositionSs.xy );
	float sceneDepth = Depth::GetLinear( i.vPositionSs.xy );
	float waterDepth = max( 0.0, sceneDepth - surfaceDepth );

	// Soft shoreline feathering and Beer-Lambert depth absorption.
	float edgeFade = i.face ? saturate( waterDepth / 16.0 ) : 1.0;
	float depthFactor = 1.0 - exp( -waterDepth / 140.0 );

	// Depth-tested screen-space refraction so foreground objects never bleed onto the water.
	float refractScale = ( i.face ? 0.018 : 0.012 ) * edgeFade;
	float2 ssOffset = tsNormal.xy * refractScale / g_vInvViewportSize;
	float2 distortedSs = i.vPositionSs.xy + ssOffset;
	float distortedDepth = Depth::GetLinear( distortedSs );
	float3 refractedScene = SampleScene( distortedDepth > surfaceDepth + 2.0 ? distortedSs : i.vPositionSs.xy );

	float3 shallowTint = lerp( float3( 1.0, 1.0, 1.0 ), saturate( g_vBottomColor * 1.35 + 0.15 ), 0.45 );
	float3 deepColor = g_vDeepBottomColor;

	float3 transmitted;
	if ( i.face )
	{
		// Looking down into water: clear near shore, absorbing into deep water colour.
		float3 tinted = refractedScene * lerp( float3( 1.0, 1.0, 1.0 ), shallowTint, edgeFade );
		transmitted = lerp( tinted, deepColor, depthFactor * 0.72 );
	}
	else
	{
		// Looking up from underwater: clear view out with subtle aquatic tint.
		transmitted = refractedScene * lerp( float3( 1.0, 1.0, 1.0 ), shallowTint, 0.35 );
	}

	// Standard s&box PBR pass for sun specular glints and sky/cubemap reflections.
	Material m = Material::From( i );
	m.Albedo = deepColor * 0.35;
	m.Normal = normalWs;
	float gloss = saturate( g_flSpecPower / 64.0 );
	m.Roughness = lerp( 0.22, 0.04, saturate( g_flSpecAmount ) * gloss );
	m.Metalness = 0.0;
	m.AmbientOcclusion = 1.0;
	m.TintMask = 1.0;
	m.Opacity = 1.0;
	m.Emission = float3( 0, 0, 0 );
	m.Transmission = 0.0;

	float3 litSurface = ShadingModelStandard::Shade( i, m ).rgb;

	float fresnel = pow( 1.0 - ndotv, 4.0 );
	float reflectWeight = i.face
		? lerp( 0.06, clamp( g_flReflectiveness, 0.25, 0.85 ), fresnel )
		: lerp( 0.04, 0.35, fresnel );

	float3 finalColor = lerp( transmitted, litSurface, reflectWeight );
	return float4( finalColor, edgeFade );
}

#endif // PS

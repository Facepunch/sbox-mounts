#include "sbox/pass.slangh"
Mode( Forward );
Mode( Depth, "depth_only.shader" );

#include "sbox/common_features.slangh"
Feature( F_ANIMATED_NORMALS, 0..1 );
StaticCombo( S_ANIMATED_NORMALS, F_ANIMATED_NORMALS, Sys( ALL ) );
Feature( F_FLOW_NORMALS, 0..1 );
StaticCombo( S_FLOW_NORMALS, F_FLOW_NORMALS, Sys( ALL ) );
FeatureRule( Allow1( F_FLOW_NORMALS, F_ANIMATED_NORMALS ), "Select one water normal animation" );
Feature( F_FRESNEL, 0..1 );
Feature( F_LIGHTMAP_WATER_FOG, 0..1 );
StaticCombo( S_FRESNEL, F_FRESNEL, Sys( ALL ) );
StaticCombo( S_LIGHTMAP_WATER_FOG, F_LIGHTMAP_WATER_FOG, Sys( ALL ) );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
#if !S_FLOW_NORMALS
	float4 extraUv : TEXCOORD8;
#endif
};

float2 g_vNormalTexCoordScale < Default2( 1, 1 ); >;
float2 g_vNormalTexCoordOffset < Default2( 0, 0 ); >;
float4 g_vExtraTexCoordScroll < Default4( 0, 0, 0, 0 ); >;
#if S_FLOW_NORMALS
float2 g_vTexCoordScale < Default2( 1, 1 ); >;
float2 g_vTexCoordOffset < Default2( 0, 0 ); >;
float2 g_vTexCoordCenter < Default2( 0.5, 0.5 ); >;
float g_flTexCoordRotation < Default( 0 ); >;
float2 g_vTexCoordScrollSpeed < Default2( 0, 0 ); >;
#endif

#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	float2 uv = i.vTexCoord.xy;
#if S_FLOW_NORMALS
	float s, c;
	sincos( radians( g_flTexCoordRotation ), s, c );
	float2 placed = uv * g_vTexCoordScale - g_vTexCoordCenter;
	o.vTextureCoords.xy = float2( c * placed.x - s * placed.y, s * placed.x + c * placed.y )
		+ g_vTexCoordCenter + g_vTexCoordOffset + g_vTexCoordScrollSpeed * g_flTime;
#else
	o.vTextureCoords.xy = uv * g_vNormalTexCoordScale + g_vNormalTexCoordOffset;
	o.extraUv = float4( (uv.x + uv.y) * 0.1, (uv.y - uv.x) * 0.1, uv.yx * 0.45 ) + g_flTime * g_vExtraTexCoordScroll;
#endif
	return FinalizeVertex( o );
}

#include "sbox/pixel.slangh"

#if S_ANIMATED_NORMALS && !S_FLOW_NORMALS
Texture2DArray g_tNormal < SrgbRead( false ); >;
#else
Texture2D g_tNormal < SrgbRead( false ); >;
#endif
Texture2D g_tFrameBufferCopyTexture < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
float4 g_vFrameBufferCopyRectangle < Attribute( "FrameBufferCopyRectangle" ); Default4( 0, 0, 1, 1 ); >;
float g_flNormalMapAnimationTimeOffset < Default( 0 ); >;
float g_flNormalMapAnimationTimePerFrame < Default( 0.1 ); >;
float g_flBumpStrength < Default( 1 ); >;
float g_flGlossiness < Default( 1 ); >;
float g_flReflectance < Default( 0.2 ); >;
float g_flRefractionAmount < Default( 1 ); >;
float3 g_vRefractionTint < Default3( 1, 1, 1 ); >;
float3 g_vWaterFogColor < Default3( 0.5, 0.5, 0.5 ); >;
float g_flWaterStart < Default( 0 ); >;
float g_flWaterDepth < Default( 35 ); >;
float3 g_vReflectionDir < Default3( 0, 0, 1 ); >;
float3 g_vReflectionColor < Default3( 1, 1, 1 ); >;
float g_flReflectionPower < Default( 1 ); >;

BoolAttribute( translucent, true );
BoolAttribute( bWantsFBCopyTexture, true );
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, ZERO );
RenderState( DepthWriteEnable, false );

#if S_FLOW_NORMALS
Texture2D g_tFlow < SrgbRead( false ); >;
Texture2D g_tNoise < SrgbRead( false ); >;
float g_flWorldPositionScale < Default( 1 ); >;
float g_flWorldUvScale < Default( 0.1 ); >;
float g_flNoiseUvScale < Default( 1 ); >;
float g_flNoiseStrength < Default( 1 ); >;
float g_flNormalUvScale < Default( 1 ); >;
float g_flFlowTimeScale < Default( 1 ); >;
float g_flNormalFlowTimeIntervalInSeconds < Default( 0.4 ); >;
float g_flNormalFlowUvScrollDistance < Default( 0.25 ); >;
float g_flNormalFlowLerpExp < Default( 1 ); >;

float3 FlowNormal( float2 uv, float2 worldPosition )
{
	float2 worldUv = worldPosition * float2( 1, -1 ) * g_flWorldPositionScale;
	float2 flow = g_tFlow.Sample( g_sAniso, uv / g_flWorldUvScale ).rg * 2 - 1;
	float noise = g_tNoise.Sample( g_sAniso, worldUv * g_flNoiseUvScale ).g;
	float phase = g_flTime * g_flFlowTimeScale / (2 * g_flNormalFlowTimeIntervalInSeconds) + noise * g_flNoiseStrength;
	float2 normalUv = worldUv / g_flNormalUvScale;
	float2 scroll = flow * g_flNormalFlowUvScrollDistance;
	float2 a = normalUv + floor( phase ) * 0.311 + scroll * frac( phase );
	float2 b = normalUv + floor( phase + 0.5 ) * 0.311 + 0.5 + scroll * frac( phase + 0.5 );
	float blend = pow( abs( 2 * frac( phase ) - 1 ), g_flNormalFlowLerpExp );
	float2 xy = lerp( g_tNormal.Sample( g_sAniso, a ).ag, g_tNormal.Sample( g_sAniso, b ).ag, blend ) * 2 - 1;
	xy *= (dot( flow, flow ) + 0.1) * g_flBumpStrength;
	float lenSq = dot( xy, xy );
	return float3( xy * rsqrt( max( 1, lenSq ) ), sqrt( saturate( 1 - lenSq ) ) );
}
#elif S_ANIMATED_NORMALS
float2 Wave( float2 uv, float first, float next, float blend )
{
	float2 a = g_tNormal.Sample( g_sAniso, float3( uv, first ) ).ag;
	float2 b = g_tNormal.Sample( g_sAniso, float3( uv, next ) ).ag;
	return lerp( a, b, blend );
}

#endif

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init( i );
#if S_FLOW_NORMALS
	m.Normal = FlowNormal( i.vTextureCoords.xy, m.WorldPosition.xy );
#else
#if S_ANIMATED_NORMALS
	uint width, height, slices;
	g_tNormal.GetDimensions( width, height, slices );
	float frame = (g_flTime + g_flNormalMapAnimationTimeOffset) / max( g_flNormalMapAnimationTimePerFrame, 0.00001 );
	float first = fmod( floor( frame ), max( 1u, slices ) );
	float next = first + 1 < slices ? first + 1 : 0;
	float blend = frac( frame );
	float2 wave = (Wave( i.vTextureCoords.xy, first, next, blend ) + Wave( i.extraUv.xy, first, next, blend ) + Wave( i.extraUv.zw, first, next, blend )) * 0.66 - 1;
#else
	float2 wave = (g_tNormal.Sample( g_sAniso, i.vTextureCoords.xy ).ag + g_tNormal.Sample( g_sAniso, i.extraUv.xy ).ag + g_tNormal.Sample( g_sAniso, i.extraUv.zw ).ag) * 0.66 - 1;
#endif
	float3 baseNormal = normalize( i.vNormalWs );
	m.Normal = normalize( float3( wave * float2( 1, -1 ) * g_flBumpStrength, 0 ) + baseNormal * sqrt( saturate( 1 - dot( wave, wave ) ) ) );
#endif
	m.Roughness = saturate( 1 - g_flGlossiness );
	float depth = saturate( (m.WorldPosition.z - Depth::GetWorldPosition( i.vPositionSs.xy ).z + g_flWaterStart) / max( g_flWaterDepth - g_flWaterStart, 0.00001 ) );
	float2 uv = CalculateViewportUv( i.vPositionSs.xy );
	float2 bent = saturate( uv - m.Normal.xy * g_flRefractionAmount * depth );
	if ( Depth::Get( bent * g_vViewportSize + g_vViewportOffset ) > i.vPositionSs.z ) bent = uv;
	float3 refracted = g_tFrameBufferCopyTexture.SampleLevel( g_sBilinearClamp, bent * g_vFrameBufferCopyRectangle.zw, 0 ).rgb;
	float3 body = g_vWaterFogColor;
#if S_LIGHTMAP_WATER_FOG
	CombinerInput input = ShadingModelStandard::MaterialToCombinerInput( m );
	LightingTerms_t lighting = InitLightingTerms();
	ComputeDirectLighting( lighting, input );
	CalculateIndirectLighting( lighting, input );
	body *= lighting.vDiffuse.rgb + lighting.vIndirectDiffuse.rgb;
#endif
	float3 view = normalize( g_vCameraPositionWs - m.WorldPosition );
	float reflection = g_flReflectance;
#if S_FRESNEL
	reflection += (1 - reflection) * pow( 1 - saturate( dot( view, m.Normal ) ), 5 );
#endif
	float3 color = lerp( refracted * lerp( 1, g_vRefractionTint, saturate( 3.5 * depth ) ), body, depth );
	float3 environment = EnvMap::From( m.WorldPosition, m.ScreenPosition, m.Normal, m.Roughness.xx );
	color += environment * reflection * saturate( 2 * depth ) * saturate( (depth - 0.05) * 20 );
	color += g_vReflectionColor * pow( saturate( dot( g_vReflectionDir, reflect( view, m.Normal ) ) ), g_flReflectionPower );
	if ( g_bFogEnabled ) color = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color );
	return float4( color, 1 );
}

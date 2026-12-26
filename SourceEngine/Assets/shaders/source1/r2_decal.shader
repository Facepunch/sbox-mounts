// HEADER: Description = "Titanfall 2 (RTech) mesh decal: depth-biased, shadowless surface decal supporting cutout, premultiplied, straight-alpha, additive, lightmap and height fog";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Rendering" );
Feature( F_TRANSLUCENT, 0..1, "Rendering" );
Feature( F_ALPHA_BLEND, 0..1, "Rendering" );
Feature( F_ADDITIVE, 0..1, "Rendering" );
Feature( F_DOUBLE_SIDED, 0..1, "Rendering" );
Feature( F_LIGHTMAP, 0..1, "Lighting" );
Feature( F_R2_VERTEX_COLOR, 0..1, "Rendering" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vR2VertexColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float2 vR2LightmapUv : TEXCOORD16;
	float4 vR2VertexColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vR2LightmapUv = v.vTexCoord2;
	o.vR2VertexColor = v.vR2VertexColor;
	return FinalizeVertex( o );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
// Declare translucent/blend combos before pixel.slangh so sbox/pixel_states.slangh emits translucent pass metadata.
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ALPHA_BLEND, F_ALPHA_BLEND, Sys( ALL ) );
StaticCombo( S_ADDITIVE, F_ADDITIVE, Sys( ALL ) );
#define DEPTH_STATE_ALREADY_SET
#define BLEND_MODE_ALREADY_SET
#include "sbox/pixel.slangh"

StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_DOUBLE_SIDED, F_DOUBLE_SIDED, Sys( ALL ) );
StaticCombo( S_LIGHTMAP, F_LIGHTMAP, Sys( ALL ) );
StaticCombo( S_R2_VERTEX_COLOR, F_R2_VERTEX_COLOR, Sys( ALL ) );

ComboRule( Requires0( S_ALPHA_TEST, S_TRANSLUCENT ) );
ComboRule( Requires0( S_ALPHA_TEST, S_ALPHA_BLEND ) );
ComboRule( Requires0( S_ALPHA_TEST, S_ADDITIVE ) );
ComboRule( Requires0( S_TRANSLUCENT, S_ALPHA_BLEND ) );
ComboRule( Requires0( S_TRANSLUCENT, S_ADDITIVE ) );
ComboRule( Requires0( S_ALPHA_BLEND, S_ADDITIVE ) );

// Decals lie on top of already-rendered geometry: never write depth, never cast shadows, always bias depth.
BoolAttribute( DoNotCastShadows, true );
#if ( S_ALPHA_BLEND || S_ADDITIVE ) && !S_TRANSLUCENT
	BoolAttribute( translucent, true );
#endif

RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( DepthBias, 250 );
RenderState( SlopeScaleDepthBias, 0.5 );
RenderState( DepthBiasClamp, 0.0005 );

#if S_ALPHA_TEST
	RenderState( AlphaToCoverageEnable, true );
#endif

#if S_ADDITIVE
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
#elif S_ALPHA_BLEND
	// Premultiplied colour: diffuse and specular scale by opacity in the shader, emissive is not masked by it.
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( SrcBlendAlpha, ONE );
	RenderState( DstBlendAlpha, INV_SRC_ALPHA );
#elif S_TRANSLUCENT
	// Premultiplied (ONE, INV_SRC_ALPHA), matching Respawn's default translucent blend.
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif

#if S_DOUBLE_SIDED
	RenderState( CullMode, NONE );
	BoolAttribute( renderbackfaces, true );
#endif

SamplerState g_sSampler < Filter( Anisotropic ); MaxAniso( 4 ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sAuxSampler < Filter( Bilinear ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_col", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

CreateInputTexture2D( Normal, Linear, 8, "None", "_nml", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Gloss, Linear, 8, "None", "_gls", ",0/,0/0", Default4( 0.3, 0.3, 0.3, 1.0 ) );
Texture2D g_tGloss < Channel( RGBA, Box( Gloss ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Specular, Srgb, 8, "None", "_spc", ",0/,0/0", Default4( 0.04, 0.04, 0.04, 1.0 ) );
Texture2D g_tSpecular < Channel( RGBA, Box( Specular ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Occlusion, Linear, 8, "None", "_ao", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tOcclusion < Channel( RGBA, Box( Occlusion ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Cavity, Linear, 8, "None", "_cav", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tCavity < Channel( RGBA, Box( Cavity ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Emissive, Srgb, 8, "None", "_ilm", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 1.0 ) );
Texture2D g_tEmissive < Channel( RGBA, Box( Emissive ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( EmissiveMultiply, Srgb, 8, "None", "_ilm2", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tEmissiveMultiply < Channel( RGBA, Box( EmissiveMultiply ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Opacity, Linear, 8, "None", "_opa", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tOpacity < Channel( RGBA, Box( Opacity ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( LayerBlend, Linear, 8, "None", "_bm", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 1.0 ) );
Texture2D g_tLayerBlend < Channel( RGBA, Box( LayerBlend ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

SamplerState g_sLightmapSampler < Filter( Bilinear ); AddressU( CLAMP ); AddressV( CLAMP ); >;
CreateInputTexture2D( LightmapColor, Linear, 8, "None", "_lm", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tLightmapColor < Channel( RGBA, Box( LightmapColor ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
CreateInputTexture2D( LightmapDirection, Linear, 8, "None", "_lmd", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 0.0 ) );
Texture2D g_tLightmapDirection < Channel( RGBA, Box( LightmapDirection ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float3 g_vSkyLightColor < Default3( 0.0, 0.0, 0.0 ); >;
float g_flLightmapScale < Default( 1.0 ); Range( 0.0, 16.0 ); >;

CreateInputTexture2D( R2RealTimeLightIds, Linear, 8, "None", "_rtl", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tR2RealTimeLightIds < Channel( RGBA, Box( R2RealTimeLightIds ), Linear ); OutputFormat( RGBA16161616 ); SrgbRead( false ); >;
CreateInputTexture2D( R2RealTimeLightVisibility, Linear, 8, "None", "_rtv", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tR2RealTimeLightVisibility < Channel( RGBA, Box( R2RealTimeLightVisibility ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
CreateInputTexture2D( R2WorldLights, Linear, 8, "None", "_wl", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tR2WorldLights < Channel( RGBA, Box( R2WorldLights ), Linear ); OutputFormat( RGBA32323232F ); SrgbRead( false ); >;

#include "r2_height_fog.hlsl"

float SkyVisibility( float3 normal, float3 direction )
{
	float strength2 = dot( direction, direction );
	float facing = dot( normal, direction );
	return saturate( ( max( strength2, facing ) + facing ) * sqrt( strength2 ) * 0.5 );
}

float3 WorldLight( uint index, float3 positionWs, float3 normal )
{
	float4 position = g_tR2WorldLights.Load( int3( 0, index, 0 ) );
	float4 color = g_tR2WorldLights.Load( int3( 1, index, 0 ) );
	uint kind = (uint)color.w;
	if ( kind & 4 )
		return 0;
	float4 spot = g_tR2WorldLights.Load( int3( 2, index, 0 ) );
	float4 attenuation = g_tR2WorldLights.Load( int3( 3, index, 0 ) );
	float3 toLight = position.xyz - positionWs;
	float distance2 = dot( toLight, toLight );
	float3 l = toLight * rsqrt( max( distance2, 1e-6 ) );
	float falloff;
	if ( kind & 1 )
	{
		float window = max( 1.0 - ( attenuation.w * distance2 ) * ( attenuation.w * distance2 ), 0.0 );
		falloff = window * window / ( distance2 + 1.0 );
	}
	else
	{
		float x2 = saturate( max( distance2 * position.w * position.w, attenuation.w ) );
		falloff = 1.0 + attenuation.y * sqrt( x2 ) + attenuation.z * x2;
	}
	if ( kind & 2 )
	{
		float cone = saturate( spot.w + dot( spot.xyz, l ) );
		falloff *= lerp( cone, cone * cone, attenuation.x );
	}
	return color.rgb * max( falloff, 0.0 ) * saturate( dot( normal, l ) );
}

float3 RealTimeLights( float3 positionWs, float3 normal, float2 lightmapUv )
{
	uint width, height;
	g_tR2RealTimeLightIds.GetDimensions( width, height );
	if ( width <= 1 )
		return 0;
	int2 texel = int2( lightmapUv * float2( width, height ) );
	uint4 indices = (uint4)round( g_tR2RealTimeLightIds.Load( int3( texel, 0 ) ) * 65535.0 );
	[branch]
	if ( all( indices == 65535 ) )
		return 0;
	float4 visibility = g_tR2RealTimeLightVisibility.SampleLevel( g_sLightmapSampler, lightmapUv, 0 );
	float3 total = 0;
	[unroll]
	for ( int slot = 0; slot < 4; slot++ )
	{
		if ( indices[slot] != 65535 )
			total += WorldLight( indices[slot], positionWs, normal ) * visibility[slot];
	}
	return total;
}

float4 ShadeR2Decal( PixelInput i, Material m, float3 specular, float cavity, float3 indirect, float3 realTimeDiffuse, float emissiveAlpha )
{
	m.WorldPositionWithOffset = i.vPositionWithOffsetWs;
	m.WorldPosition = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	m.ScreenPosition = i.vPositionSs;
	m.GeometricNormal = i.vNormalWs.xyz;
	#if ( S_RENDER_BACKFACES ) || S_DOUBLE_SIDED
		m.GeometricNormal *= i.face ? 1.0f : -1.0f;
	#endif
	#if !( S_RENDER_BACKFACES ) && !S_DOUBLE_SIDED && !defined( SBOX_TURNS_BACK_FACES )
		if ( !i.face )
		{
			m.GeometricNormal = -m.GeometricNormal;
			if ( dot( m.Normal, m.GeometricNormal ) < 0.0 ) m.Normal = -m.Normal;
		}
	#endif

	AdjustAlphaToCoverage( m );

	#ifdef FORWARD_NORMALS_KEEP
		ForwardNormalsKeep( m.Normal, m.Roughness );
	#endif

	LightingTerms_t lighting = InitLightingTerms();
	CombinerInput f = ShadingModelStandard::MaterialToCombinerInput( m );
	f.vSpecularColor = saturate( specular );
	ComputeDirectLighting( lighting, f );
	CalculateIndirectLighting( lighting, f );
	#if S_LIGHTMAP
		lighting.vIndirectDiffuse = indirect;
	#endif

	float3 diffuseAO = CalculateDiffuseAmbientOcclusion( f, lighting );
	lighting.vIndirectDiffuse *= diffuseAO;
	lighting.vDiffuse *= lerp( 1.0, diffuseAO, f.flAmbientOcclusionDirectDiffuse );
	float3 specularAO = CalculateSpecularAmbientOcclusion( f, lighting );
	lighting.vIndirectSpecular *= specularAO * cavity;
	lighting.vSpecular *= lerp( 1.0, specularAO, f.flAmbientOcclusionDirectSpecular ) * cavity;
	float3 diffuse = ( lighting.vDiffuse + lighting.vIndirectDiffuse + realTimeDiffuse ) * f.vDiffuseColor;
	float3 spec = lighting.vSpecular + lighting.vIndirectSpecular;

	#if S_TRANSLUCENT
		float3 emitted = f.vEmissive * emissiveAlpha;
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
		{
			float4 visColor = float4( diffuse * m.Opacity + emitted + spec, m.Opacity );
			return ShadingModelStandard::DoToolsVis( visColor, m, lighting );
		}
		if ( g_vR2FogDensity.w > 0.0 )
		{
			float4 fog = R2ComputeHeightFog( m.WorldPosition, g_vCameraPositionWs );
			float transmittance = 1.0 - fog.a;
			diffuse = lerp( diffuse, fog.rgb, fog.a ) * m.Opacity;
			emitted *= transmittance;
			spec *= transmittance;
		}
		else if ( g_bFogEnabled )
		{
			diffuse = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, diffuse ) * m.Opacity;
			float transmittance = Fog::Transmittance( m.WorldPosition, m.ScreenPosition.xy );
			emitted *= transmittance;
			spec *= transmittance;
		}
		else
		{
			diffuse *= m.Opacity;
		}
		return float4( diffuse + emitted + spec, m.Opacity );
	#elif S_ALPHA_BLEND
		// Premultiplied blend: diffuse and specular scale with opacity, emissive only loses the fog's transmittance.
		float3 surfaceColor = diffuse + spec;
		float3 emitted = f.vEmissive * emissiveAlpha;
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
		{
			float4 visColor = float4( surfaceColor * m.Opacity + emitted, m.Opacity );
			return ShadingModelStandard::DoToolsVis( visColor, m, lighting );
		}
		if ( g_vR2FogDensity.w > 0.0 )
		{
			float4 fog = R2ComputeHeightFog( m.WorldPosition, g_vCameraPositionWs );
			surfaceColor = lerp( surfaceColor, fog.rgb, fog.a ) * m.Opacity;
			emitted *= 1.0 - fog.a;
		}
		else if ( g_bFogEnabled )
		{
			surfaceColor = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, surfaceColor ) * m.Opacity;
			emitted *= Fog::Transmittance( m.WorldPosition, m.ScreenPosition.xy );
		}
		else
		{
			surfaceColor *= m.Opacity;
		}
		return float4( surfaceColor + emitted, m.Opacity );
	#else
		// Alpha to coverage reads the adjusted opacity from the output alpha.
		#if S_ALPHA_TEST
			float4 color = float4( diffuse + f.vEmissive + spec, m.Opacity );
		#else
			float4 color = float4( diffuse + f.vEmissive + spec, 1.0 );
		#endif
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
			return ShadingModelStandard::DoToolsVis( color, m, lighting );
		if ( g_vR2FogDensity.w > 0.0 )
			color.rgb = R2ApplyHeightFog( color.rgb, m.WorldPosition, false );
		else if ( g_bFogEnabled )
			color.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color.rgb );
		return color;
	#endif
}

float g_flUseColorAlpha < Default( 0.0 ); Range( 0.0, 1.0 ); >;
float g_flR2AlphaReference < Default( 0.5 ); Range( 0.0, 1.0 ); >;
float g_flR2Unlit < Default( 0.0 ); >;
float4 g_vR2AlbedoTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_vR2EmissiveTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_vR2AlphaEdgeFade < Default4( 0.0, 1.0, 1.0, 0.0 ); >;
float3 g_vR2AlphaDistanceFade < Default3( 0.0, 1.0, 0.0 ); >;
float4 g_vR2UvRotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;
float3 g_vR2UvTranslate < Default3( 0.0, 0.0, 0.0 ); >;
float4 g_vR2Uv2RotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;
float3 g_vR2Uv2Translate < Default3( 0.0, 0.0, 0.0 ); >;
float4 g_vR2Uv3RotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;
float3 g_vR2Uv3Translate < Default3( 0.0, 0.0, 0.0 ); >;
float4 g_vR2SurfaceUvChannels < Default4( -1.0, -1.0, -1.0, -1.0 ); >;
float4 g_vR2AuxUvChannels < Default4( -1.0, -1.0, -1.0, -1.0 ); >;
float g_flR2EmissiveMultiply < Default( 0.0 ); >;
float g_flR2EmissiveMultiplyUvChannel < Default( -1.0 ); >;
float g_flR2LayeredOpacity < Default( 0.0 ); >;
float g_flR2LayerBlendRamp < Default( 0.0 ); >;
float g_flR2VertexTint < Default( 0.0 ); >;
float g_flR2VertexAlpha < Default( 0.0 ); >;
float g_flR2HasUvTransform < Default( 1.0 ); >;
float g_flR2HasNormal < Default( 1.0 ); >;
float g_flR2HasGloss < Default( 1.0 ); >;
float g_flR2HasSpecular < Default( 1.0 ); >;
float g_flR2HasOpacity < Default( 1.0 ); >;
float g_flR2HasEmissive < Default( 1.0 ); >;
float g_flR2HasOcclusion < Default( 1.0 ); >;
float g_flR2HasCavity < Default( 1.0 ); >;
float g_flR2HasRealTimeLights < Default( 1.0 ); >;

float2 R2TransformUv( float2 meshUv, float4 rotScale, float3 translate )
{
	return float2( dot( meshUv, rotScale.xy ), dot( meshUv, rotScale.zw ) )
		+ translate.xy * ( translate.z > 0.5 ? g_flTime : 1.0 );
}

float2 R2SampleUv( float2 meshUv, float2 fallbackUv, float channel )
{
	if ( g_flR2HasUvTransform < 0.5 )
		return meshUv;
	if ( channel < -0.5 )
		return fallbackUv;
	if ( channel < 0.5 )
		return meshUv;
	if ( channel < 1.5 )
		return R2TransformUv( meshUv, g_vR2UvRotScale, g_vR2UvTranslate );
	if ( channel < 2.5 )
		return R2TransformUv( meshUv, g_vR2Uv2RotScale, g_vR2Uv2Translate );
	return R2TransformUv( meshUv, g_vR2Uv3RotScale, g_vR2Uv3Translate );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 meshUv = i.vTextureCoords.xy;
	float2 uv = g_flR2HasUvTransform > 0.5 ? R2TransformUv( meshUv, g_vR2UvRotScale, g_vR2UvTranslate ) : meshUv;

	#if S_LIGHTMAP || S_R2_VERTEX_COLOR
		float4 vertexColor = i.vR2VertexColor;
	#else
		float4 vertexColor = float4( 1.0, 1.0, 1.0, 0.0 );
	#endif

	float2 colorUv = R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.x );
	float4 color = float4( 1.0, 1.0, 1.0, 1.0 );
	bool colorSampled = false;
	float opacity = g_vR2AlbedoTint.a;
	if ( g_flR2HasOpacity > 0.5 )
		opacity *= Tex2DS( g_tOpacity, g_sSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.w ) ).r;
	if ( g_flUseColorAlpha > 0.5 )
	{
		color = Tex2DS( g_tColor, g_sSampler, colorUv );
		colorSampled = true;
		opacity *= color.a;
	}
	#if S_LIGHTMAP || S_R2_VERTEX_COLOR
		if ( g_flR2VertexAlpha > 0.5 )
			opacity *= vertexColor.a;
	#endif
	if ( g_flR2LayeredOpacity > 0.5 )
	{
		float layerMask = Tex2DS( g_tLayerBlend, g_sSampler, uv ).r;
		float layerWeight = saturate( ( g_flR2LayerBlendRamp + 1.0 ) * vertexColor.a + g_flR2LayerBlendRamp * ( layerMask - 1.0 ) );
		opacity *= 1.0 - layerWeight;
	}

	float3 positionWs = i.vPositionWithOffsetWs.xyz;
	float3 worldPosition = positionWs + g_vHighPrecisionLightingOffsetWs.xyz;
	if ( g_vR2AlphaEdgeFade.w > 0.5 || g_vR2AlphaDistanceFade.z > 0.5 )
	{
		float3 fromCamera = worldPosition - g_vCameraPositionWs;
		float cameraDistance = length( fromCamera );
		if ( g_vR2AlphaEdgeFade.w > 0.5 )
		{
			float edge = max( 1.0 - abs( dot( normalize( i.vNormalWs ), fromCamera / max( cameraDistance, 1e-4 ) ) ), 0.0 );
			opacity *= max( lerp( g_vR2AlphaEdgeFade.y, g_vR2AlphaEdgeFade.z, pow( edge, g_vR2AlphaEdgeFade.x ) ), 0.0 );
		}
		if ( g_vR2AlphaDistanceFade.z > 0.5 )
			opacity *= saturate( cameraDistance * g_vR2AlphaDistanceFade.x + g_vR2AlphaDistanceFade.y );
	}

	#if S_ALPHA_TEST
		// Single-sample and unlit passes clip here; lit MSAA passes clip below 1/255 and leave edges to AdjustAlphaToCoverage.
		if ( g_nMSAASampleCount <= 1 || g_flR2Unlit > 0.5 )
			clip( opacity - g_flR2AlphaReference );
		else
			clip( opacity - 1.0 / 255.0 );
	#elif S_TRANSLUCENT || S_ALPHA_BLEND || S_ADDITIVE
		// Skip shading on transparent decal border texels unless unmasked emissive is active.
		if ( g_flR2HasEmissive < 0.5 || g_vR2EmissiveTint.w > 0.5 )
			clip( opacity - 0.0001 );
	#endif

	if ( !colorSampled )
		color = Tex2DS( g_tColor, g_sSampler, colorUv );
	float3 emissive = 0.0;
	if ( g_flR2HasEmissive > 0.5 )
	{
		emissive = Tex2DS( g_tEmissive, g_sSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.z ) ).rgb
			* g_vR2EmissiveTint.rgb;
		if ( g_flR2EmissiveMultiply > 0.5 )
			emissive *= Tex2DS( g_tEmissiveMultiply, g_sSampler, R2SampleUv( meshUv, uv, g_flR2EmissiveMultiplyUvChannel ) ).rgb;
	}

	float emissiveAlpha = g_vR2EmissiveTint.w > 0.5 ? opacity : 1.0;

	#if S_ADDITIVE
		color.rgb *= g_vR2AlbedoTint.rgb;
		if ( g_flR2VertexTint > 0.5 )
			color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
		float3 addColor = color.rgb * opacity + emissive * emissiveAlpha;
		if ( g_vR2FogDensity.w > 0.0 )
			addColor = R2ApplyHeightFog( addColor, worldPosition, true );
		else if ( g_bFogEnabled )
			addColor *= Fog::Transmittance( worldPosition, i.vPositionSs.xy );
		return float4( addColor, 1.0 );
	#endif

	if ( g_flR2Unlit > 0.5 )
	{
		color.rgb *= g_vR2AlbedoTint.rgb;
		if ( g_flR2VertexTint > 0.5 )
			color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
		float3 unlit = color.rgb;
		float transmittance = 1.0;
		if ( g_vR2FogDensity.w > 0.0 )
		{
			float4 fog = R2ComputeHeightFog( worldPosition, g_vCameraPositionWs );
			unlit = lerp( unlit, fog.rgb, fog.a );
			transmittance = 1.0 - fog.a;
		}
		else if ( g_bFogEnabled )
		{
			unlit = Fog::Apply( worldPosition, i.vPositionSs.xy, unlit );
			transmittance = Fog::Transmittance( worldPosition, i.vPositionSs.xy );
		}
		#if S_TRANSLUCENT
			return float4( unlit * opacity + emissive * emissiveAlpha * transmittance, opacity );
		#elif S_ALPHA_BLEND
			return float4( unlit * opacity + emissive * emissiveAlpha * transmittance, opacity );
		#else
			return float4( unlit + emissive, 1.0 );
		#endif
	}

	float2 xy = g_flR2HasNormal > 0.5 ? Tex2DS( g_tNormal, g_sSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.y ) ).rg * 2.0 - 1.0 : float2( 0.0, 0.0 );
	float gloss = g_flR2HasGloss > 0.5 ? Tex2DS( g_tGloss, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.z ) ).r : 0.3;
	float3 specular = g_flR2HasSpecular > 0.5 ? Tex2DS( g_tSpecular, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.w ) ).rgb : float3( 0.04, 0.04, 0.04 );
	color.rgb *= g_vR2AlbedoTint.rgb;
	if ( g_flR2VertexTint > 0.5 )
		color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
	float occlusion = g_flR2HasOcclusion > 0.5 ? Tex2DS( g_tOcclusion, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.x ) ).r : 1.0;
	float cavity = g_flR2HasCavity > 0.5 ? Tex2DS( g_tCavity, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.y ) ).r : 1.0;

	Material m = Material::Init();
	m.Albedo = color.rgb;
	m.Normal = g_flR2HasNormal > 0.5
		? TransformNormal( float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs )
		: normalize( i.vNormalWs );
	#if S_DOUBLE_SIDED
		if ( !i.face )
			m.Normal = -m.Normal;
	#endif
	m.Roughness = saturate( 1.0 - gloss );
	m.Metalness = saturate( max( specular.r, max( specular.g, specular.b ) ) );
	m.AmbientOcclusion = occlusion;
	m.Emission = emissive;

	float3 indirect = 0.0;
	float3 realTimeDiffuse = 0.0;
	#if S_LIGHTMAP
		float4 baked = Tex2DS( g_tLightmapColor, g_sLightmapSampler, i.vR2LightmapUv );
		float3 direction = Tex2DS( g_tLightmapDirection, g_sLightmapSampler, i.vR2LightmapUv ).rgb * 2.007874 - 1.0;
		indirect = ( baked.rgb * ( baked.a * 3.984375 + 0.015625 ) * saturate( dot( m.Normal, normalize( i.vNormalWs ) ) )
			+ g_vSkyLightColor * SkyVisibility( m.Normal, direction ) ) * g_flLightmapScale;
		if ( g_flR2HasRealTimeLights > 0.5 )
			realTimeDiffuse = RealTimeLights( worldPosition, m.Normal, i.vR2LightmapUv ) * g_flLightmapScale;
	#endif
	m.Opacity = opacity;
	m.Transmission = 0;
	m.TextureCoords = colorUv;

	return ShadeR2Decal( i, m, specular, cavity, indirect, realTimeDiffuse, emissiveAlpha );
}
#endif

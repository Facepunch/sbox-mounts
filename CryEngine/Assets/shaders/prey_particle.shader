// What Prey's particles look like: ink that eats itself away, glows that bend, and air that shimmers.
// HEADER: Description = "Prey particles";

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"
#define S_TRANSLUCENT 1
#include "sbox/shared.slangh"

struct VertexInput
{
	float3 Position : POSITION < Semantic( None ); >;
	float4 Color : COLOR0 < Semantic( None ); >;
	float4 Glow : COLOR1 < Semantic( None ); >;		// a: how much light from around it takes
	float4 Where : TEXCOORD0 < Semantic( None ); >;	// across, down, how much of the next picture, how far it's pushed about
	float4 Clip : TEXCOORD1 < Semantic( None ); >;	// from where, over how much, the two pictures
	float4 Kind : TEXCOORD2 < Semantic( None ); >;	// pictures across and down the sheet, how soft it ends, how much it refracts, or -1 when it has a mask
	float4 Bending : TEXCOORD3 < Semantic( None ); >;	// how far, how fast, how often it repeats, and whether it flows
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 Color : TEXCOORD8;
	float4 Glow : TEXCOORD9;
	float4 Where : TEXCOORD10;
	nointerpolation float4 Clip : TEXCOORD11;
	nointerpolation float4 Kind : TEXCOORD12;
	nointerpolation float4 Bending : TEXCOORD13;
};

#include "sbox/shading.slangh"
#include "sbox/light_probe_volume.slangh"
#include "sbox/light_binner.slangh"
#include "sbox/ddgi.slangh"
#include "sbox/math.slangh"
#include "sbox/lighting.slangh"

// What reaches it from one light, from whichever side
float3 LightFrom( float3 at, BinnedLight light )
{
	if ( !light.IsDiffuseEnabled() )
		return 0;
	float3 to = light.GetPosition() - at;
	float far = dot( to, to );
	float cone = dot( to * rsqrt( far ), -light.GetDirection() ) - light.SpotLightInnerOuterConeCosines.y;
	if ( ( far > light.RadiusSquared ) | ( cone <= 0.0 ) )
		return 0;

	float shadow = 1;
	if ( light.HasDynamicShadows() )
	{
		if ( light.Type == LightType::LightTypePoint )
			shadow = ProjectedShadowCube::GetVisibility( light.ShadowMapIndex, at );
		else if ( light.Type == LightType::LightTypeSpot )
			shadow = ProjectedShadow::GetVisibility( light.ShadowMapIndex, at, float2( 0, 0 ) );
	}
	float falloff = CalculateDistanceFalloff( far, light.LinearFalloff, light.QuadraticFalloff, light.FalloffBias, 1.0 );
	return light.Color * ( falloff * saturate( cone * light.SpotLightInnerOuterConeCosines.z ) * shadow );
}

float3 Around( float3 at, float4 onScreen )
{
	float3 result = 0;
	if ( g_DirectionalLightEnabled )
		result += g_DirectionalLightColor.rgb * ( g_DirectionalLightCascadeCount > 0 ? DirectionalLightShadow::GetVisibility( at, float4( 0, 0, 0, 0 ) ) : 1.0f );

	float2 uv = saturate( onScreen.xy / max( onScreen.w, 0.01 ) * float2( 0.5, -0.5 ) + 0.5 );
	float depth = clamp( dot( at - g_vCameraPositionWs, g_vCameraDirWs ), ClusterZParams.z, ClusterZParams.w );
	uint3 cell = min( uint3( float3( uv * ClusterCounts.xy, Cluster::DepthToSlice( depth ) ) ), uint3( ClusterCounts.xyz ) - 1 );
	const uint flat = Cluster::Flatten( cell );

	ClusterRange lights = Cluster::Query( ClusterItemType_Light, flat );
	ClusterForEach( lights )
		result += LightFrom( at, DynamicLightConstantByIndex( lights.Item ) );

	float3 toCamera = normalize( g_vCameraPositionWs - at );
	float3 cube = 0;
	float covered = 0;
	ClusterRange maps = Cluster::Query( ClusterItemType_EnvMap, flat );
	ClusterForEach( maps )
	{
		const uint index = maps.Item;
		const float3 inside = mul( float4( at, 1.0 ), EnvMapWorldToLocal( index ) ).xyz;
		const EnvMapBlend blend = EnvMapBlend::At( index, inside );
		if ( !blend.Reaches() )
			continue;
		const float3 way = mul( float4( toCamera, 0.0f ), EnvMapWorldToLocal( index ) ).xyz;
		cube = lerp( cube, SampleEnvironmentMapLevel( way, 1.0f, index, EnvMapTexture( asDynamicUniform( UniformIndex( index ) ) ) ), 1.0 - covered );
		if ( blend.Cover( covered ) )
			break;
	}
	float3 ambient = lerp( cube, lerp( 1.0f, AmbientLightColor.rgb, AmbientLightColor.a ), AmbientLightColor.w );
	if ( DDGI::IsEnabled() )
	{
		float4 field = DDGI::EvaluateVolumes( at, toCamera, toCamera );
		ambient = field.rgb + ( 1.0f - field.a ) * ambient;
	}
	return clamp( result + ambient, 0, 100 );
}

[shader( "vertex" )] PixelInput MainVs( const VertexInput v )
{
	PixelInput o = (PixelInput)0;
	o.vPositionWs = v.Position - g_vHighPrecisionLightingOffsetWs.xyz;
	o.vPositionPs = Position3WsToPs( v.Position );
	o.vNormalWs = -g_vCameraDirWs;
	o.Color = v.Color;
	if ( v.Glow.a > 0 && v.Color.a > 0 )
		o.Color.rgb *= Around( v.Position, o.vPositionPs ) * v.Glow.a;
	o.Glow = v.Glow;
	o.Where = v.Where;
	o.Clip = v.Clip;
	o.Kind = v.Kind;
	o.Bending = v.Bending;
	return o;
}

#define CUSTOM_MATERIAL_INPUTS 1
#include "sbox/pixel.slangh"

Texture2D g_Picture < Attribute( "Picture" ); SrgbRead( false ); >;
Texture2D g_Mask < Attribute( "Mask" ); SrgbRead( false ); >;
Texture2D g_Bend < Attribute( "Bend" ); SrgbRead( false ); >;
Texture2D g_Behind < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
float4 g_BehindRectangle < Attribute( "FrameBufferCopyRectangle" ); Default4( 0.0, 0.0, 1.0, 1.0 ); >;


static float4 Kind, Bending;
#define Tiles Kind.xy

DynamicCombo( D_BLEND, 0..1, Sys( ALL ) );

#if ( D_BLEND == 1 )
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, ONE );
#else
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( BlendOp, ADD );
	RenderState( SrcBlendAlpha, ONE );
	RenderState( DstBlendAlpha, INV_SRC_ALPHA );
#endif
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

// Its place on the sheet, kept from running over into the picture beside it
float2 On( float2 at, float which )
{
	float column = fmod( which, Tiles.x ), row = floor( which / Tiles.x );
	if ( Tiles.x * Tiles.y > 1.5 )
		at = clamp( at, 0.004, 0.996 );
	return ( float2( column, row ) + at ) / Tiles;
}

float4 Look( Texture2D from, float2 at, float4 where, float4 clipping )
{
	float2 dx = ddx( at ) / Tiles, dy = ddy( at ) / Tiles;
	float4 now = from.SampleGrad( g_sTrilinearWrap, On( at, clipping.z ), dx, dy );
	if ( where.z > 0.001 )
		now = lerp( now, from.SampleGrad( g_sTrilinearWrap, On( at, clipping.w ), dx, dy ), where.z );
	return now;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Kind = i.Kind;
	Bending = i.Bending;
	float2 at = i.Where.xy;
	float4 picture;
	float2 pushed = 0;

	if ( Bending.w > 0.5 )
	{
		// It flows along, by two copies that take turns starting over
		float2 way = ( g_Bend.Sample( g_sTrilinearWrap, On( at, i.Clip.z ) ).rg * 2 - 1 ) * float2( 1, -1 ) * Bending.x;
		float turn = g_flTime * Bending.y + i.Where.w, first = frac( turn ), second = frac( turn + 0.5 );
		picture = lerp( Look( g_Picture, at - way * first, i.Where, i.Clip ), Look( g_Picture, at - way * second, i.Where, i.Clip ), abs( first * 2 - 1 ) );
	}
	else
	{
		if ( Bending.x > 0 )
		{
			float2 over = at * Bending.z + i.Where.w;
			pushed = g_Bend.Sample( g_sTrilinearWrap, over + g_flTime * Bending.y * 0.1 ).rg + g_Bend.Sample( g_sTrilinearWrap, over.yx * 1.3 - g_flTime * Bending.y * 0.07 ).rg - 1;
			at += pushed * Bending.x;
		}
		picture = Look( g_Picture, at, i.Where, i.Clip );
	}

	float alpha = saturate( ( picture.a - i.Clip.x ) / max( i.Clip.y, 0.004 ) ) * i.Color.a;
	if ( Kind.z > 0 )
	{
		float3 behind = Depth::GetWorldPosition( i.vPositionSs.xy );
		float3 here = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
		alpha *= saturate( distance( behind, here ) / Kind.z );
	}
	clip( alpha - 0.002 );

	float3 here = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
	if ( Kind.w > 0 )
	{
		float2 normal = g_Bend.Sample( g_sTrilinearWrap, at + i.Where.w + g_flTime * 0.03 ).rg * 2 - 1;
		float2 screen = saturate( CalculateViewportUv( i.vPositionSs.xy ) + normal * Kind.w * alpha );
		float3 through = g_Behind.SampleLevel( g_sBilinearClamp, screen * g_BehindRectangle.zw, 0 ).rgb;
		return float4( through, saturate( alpha * 4 ) );
	}

	float3 color = SrgbGammaToLinear( picture.rgb );
	float3 glow = color * i.Glow.rgb;
	if ( Kind.w < 0 )
		glow = SrgbGammaToLinear( Look( g_Mask, at, i.Where, i.Clip ).rgb ) * i.Glow.rgb;

	float3 result = color * i.Color.rgb * saturate( i.Glow.a * 100 ) + glow;

	if ( g_bFogEnabled )
	{
		#if ( D_BLEND == 1 )
			alpha *= Fog::Transmittance( here, i.vPositionSs.xy, 1 );
		#else
			result = Fog::Apply( here, i.vPositionSs.xy, result, 1 );
		#endif
	}
	return float4( result, alpha );
}

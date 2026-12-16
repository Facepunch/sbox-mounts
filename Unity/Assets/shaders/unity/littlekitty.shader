// HEADER: Description = "Little Kitty, Big City material";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Transparency" );
Feature( F_TRANSLUCENT, 0..1, "Transparency" );
Feature( F_TRIPLANAR, 0..1, "Little Kitty" );
Feature( F_EYES, 0..1, "Little Kitty" );
Feature( F_FOLIAGE, 0..1, "Little Kitty" );
Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

float g_flShakeDisplacement < Default( 1 ); >;
float g_flShakeTime < Default( 0.5 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
StaticCombo( S_FOLIAGE, F_FOLIAGE, Sys( ALL ) );

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	#if S_FOLIAGE
		// Red is how far a vertex can sway, and green offsets its timing.
		float3 normal;
		float4 tangent;
		VS_DecodeObjectSpaceNormalAndTangent( v, normal, tangent );
		float phase = dot( v.vPositionOs, float3( 1, 1, 1 ) ) / 39.37 * v.vColor.g + g_flTime * g_flShakeTime;
		float2 wave = frac( phase * float2( 1.975, 0.793 ) ) * 2 - 1;
		wave = frac( wave * 0.05 + 0.5 ) * 2 - 1;
		wave = smoothstep( 0, 1, abs( wave ) );
		v.vPositionOs += normal * (wave.x + wave.y) * g_flShakeDisplacement * v.vColor.r * 0.4 * 39.37;
	#endif

	return FinalizeVertex( ProcessVertex( v ) );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_TRIPLANAR, F_TRIPLANAR, Sys( ALL ) );
StaticCombo( S_EYES, F_EYES, Sys( ALL ) );

#if S_TRANSLUCENT
	#define BLEND_MODE_ALREADY_SET
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif

#include "sbox/pixel.slangh"
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );
SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", "Color,0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( OverlayMap, Srgb, 8, "None", "_color", "Overlay,0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", "Normal,0/,0/0", Default4( 1, 0.5, 1, 0.5 ) );
CreateInputTexture2D( EmissionMap, Srgb, 8, "None", "_color", "Emission,0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( GlossMask, Linear, 8, "None", "_mask", "Gloss,0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( ReflectionMask, Linear, 8, "None", "_mask", "Reflection,0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tOverlay < Channel( RGBA, Box( OverlayMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tEmission < Channel( RGBA, Box( EmissionMap ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tGlossMask < Channel( RGBA, Box( GlossMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tReflectionMask < Channel( RGBA, Box( ReflectionMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

float4 g_vTexCoordTransform < Default4( 1, 1, 0, 0 ); >;
float3 g_vMainColor < Default3( 1, 1, 1 ); >;
float3 g_vHighlightColor < Default3( 0.8, 0.8, 0.8 ); >;
float3 g_vShadowColor < Default3( 0, 0.05, 0.15 ); >;
float g_flShadowIntensity < Default( 0.75 ); >;
float g_flSaturation < Default( 1 ); >;
float g_flOpacity < Default( 1 ); >;
bool g_bFadeHighlights < Default( 0 ); >; // glass keeps its highlights and reflections where it's clear, water doesn't
float g_flTriplanarScale < Default( 1 ); >;

float g_flOverlay < Default( 0 ); >;
float g_flOverlayScale < Default( 0.15 ); >;
float g_flOverlayScroll < Default( 0 ); >;

float3 g_vGlossColor < Default3( 1, 1, 1 ); >;
float g_flGlossIntensity < Default( 0 ); >;
float g_flGlossiness < Default( 0.5 ); >;
float g_flGlossSoftness < Default( 0.3 ); >;

float g_flReflection < Default( 0 ); >;
float g_flReflectionRoughness < Default( 0 ); >;

float3 g_vRimColor < Default3( 0, 0, 0 ); >;
float g_flRimUnfill < Default( 1.5 ); >;
float g_flRimSoftness < Default( 1 ); >;

// The sky and ground light of the game's own maps. Other scenes don't set it and use their own ambient light.
float4 g_vAmbient < Attribute( "UnityAmbient" ); Default4( 0, 0, 0, 0 ); >;
float3 g_vAmbientUp < Attribute( "UnityAmbientUp" ); Default3( 0, 0, 0 ); >;

bool g_bOutline < Default( 1 ); >;
static const float3 OutlineColor = float3( 0.2076, 0.0558, 0.1537 );

float3 g_vEmission < Default3( 0, 0, 0 ); >;
float g_flNormalStrength < Default( 0 ); >;

float4 g_vSclera < Default4( 0, 0, 0.5, 0 ); >; // position, radius, squeeze
float4 g_vIris < Default4( 0, 0, 0.5, 0 ); >; // position, radius, squeeze
float g_flScleraAngle < Default( 0 ); >;
float g_flIrisAngle < Default( 0 ); >;
float g_flPupilRadius < Default( 0.4 ); >;
float4 g_vEyelids < Default4( 0, 1, -1, 1 ); >; // bias and opening of the outer, then the inner lid
float3 g_vBackgroundColor < Default3( 1, 1, 1 ); >;
float3 g_vScleraColor < Default3( 1, 1, 1 ); >;
float3 g_vIrisColor < Default3( 1, 1, 1 ); >;
float3 g_vPupilColor < Default3( 0, 0, 0 ); >;
float3 g_vEyelidColor < Default3( 0, 0, 0 ); >;
float4 g_vInnerEyelidColor < Default4( 0, 0, 0, 0 ); >;

#if S_EYES
	float2 Direction( float angle )
	{
		float2 direction;
		sincos( angle, direction.y, direction.x );
		return direction;
	}

	// The centre of a circle that covers this point if it's in the ellipse that squeezing the circle along an axis makes.
	float2 Squeeze( float2 uv, float2 center, float radius, float2 axis, float amount )
	{
		float2 edge = center + sign( dot( center - uv, axis ) ) * radius * axis;
		return center + dot( edge - uv, axis ) * amount * axis;
	}

	float3 EyeColor( float2 uv )
	{
		float2 center = g_vSclera.xy + 0.5;
		float radius = g_vSclera.z;
		float2 across = Direction( g_flScleraAngle + 1.570796 );
		if ( distance( uv, Squeeze( uv, center, radius, across, g_vSclera.w ) ) > radius ) return g_vBackgroundColor;

		float3 color = g_vScleraColor;
		float2 iris = center + radius * g_vIris.xy;
		float irisRadius = radius * g_vIris.z;
		if ( distance( uv, iris ) <= irisRadius ) color = g_vIrisColor;

		float pupilRadius = irisRadius * g_flPupilRadius;
		if ( distance( uv, Squeeze( uv, iris, pupilRadius, Direction( g_flIrisAngle ), g_vIris.w ) ) <= pupilRadius ) color = g_vPupilColor;

		// The inner lid leaves a lens shaped gap, where two large circles overlap.
		float2 along = Direction( g_flScleraAngle );
		float2 gap = center - radius * g_vEyelids.z * along;
		float width = (abs( g_vEyelids.z ) + 1) * radius;
		float height = width * g_vEyelids.w;
		float2 top = gap + height * along;
		float2 bottom = gap - height * along;
		float chord = distance( top, gap - width * float2( along.y, -along.x ) );
		float lens = chord * chord / max( 2 * height, 0.0001 );
		bool open = height != 0 && distance( uv, top - lens * along ) <= lens && distance( uv, bottom + lens * along ) <= lens;
		if ( !open ) color = lerp( color, g_vInnerEyelidColor.rgb, g_vInnerEyelidColor.a );

		float2 lid = center + radius * g_vEyelids.x * g_vEyelids.y * across;
		if ( distance( uv, Squeeze( uv, lid, radius, across, g_vSclera.w - g_vEyelids.y + 1 ) ) > radius ) color = g_vEyelidColor;
		return color;
	}
#endif

// Textures without texture coordinates are laid over the world on three planes, one for each axis.
float4 SampleWorld( Texture2D map, float3 position, float3 normal, float scale )
{
	float3 weights = abs( normal );
	weights /= weights.x + weights.y + weights.z;
	weights *= step( 0.05, weights );
	weights /= weights.x + weights.y + weights.z;
	position *= scale;
	float4 x = map.Sample( g_sWrap, float2( position.z * (normal.x < 0 ? -1 : 1), position.y ) );
	float4 y = map.Sample( g_sWrap, float2( position.x * (normal.y < 0 ? -1 : 1), position.z ) );
	float4 z = map.Sample( g_sWrap, float2( position.x * (normal.z < 0 ? -1 : 1), position.y ) );
	return x * weights.x + y * weights.y + z * weights.z;
}

// How much a pixel is on the edge of something, where one neighbour is many times further away than the opposite one.
float Outline( float2 pixel )
{
	// A pixel on both sides of the edge, at the resolution of the game's own screenshots.
	float width = max( round( g_vViewportSize.y / 1080 ), 1 );
	pixel = clamp( pixel, width + 0.5, g_vViewportSize.xy - width - 0.5 );
	if ( Depth::GetNormalized( pixel ) <= 0 ) return 0;

	float3 center = Depth::GetWorldPosition( pixel );
	float2 before = float2( distance( center, Depth::GetWorldPosition( pixel - float2( width, 0 ) ) ), distance( center, Depth::GetWorldPosition( pixel - float2( 0, width ) ) ) );
	float2 after = float2( distance( center, Depth::GetWorldPosition( pixel + float2( width, 0 ) ) ), distance( center, Depth::GetWorldPosition( pixel + float2( 0, width ) ) ) );
	float2 ratio = max( before, after ) / max( min( before, after ), 0.0001 );
	return smoothstep( 0, 1, saturate( (ratio.x + ratio.y) * 0.0707 - 0.3333 ) ) * 0.8;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init( i );
	float2 uv = i.vTextureCoords.xy * g_vTexCoordTransform.xy + g_vTexCoordTransform.zw;
	float3 normal = normalize( m.Normal );

	// The game's world is in metres with Y up.
	float3 position = float3( -m.WorldPosition.y, m.WorldPosition.z, m.WorldPosition.x ) / 39.37;
	position = float3( -position.x, position.y, 1 - position.z );
	float3 worldNormal = float3( -normal.y, normal.z, normal.x );

	#if S_TRIPLANAR
		float4 color = SampleWorld( g_tColor, position, worldNormal, g_flTriplanarScale );
	#else
		float4 color = g_tColor.Sample( g_sWrap, uv );
	#endif

	m.Opacity = color.a;
	#if S_TRANSLUCENT
		m.Opacity *= g_flOpacity;
	#endif
	AdjustAlphaToCoverage( m );
	if ( DepthNormals::WantsDepthNormals() ) return DepthNormals::Output( normal, 1, m.Opacity );

	if ( g_flNormalStrength != 0 )
	{
		float4 packed = g_tNormal.Sample( g_sWrap, uv );
		float2 slope = float2( packed.r * packed.a, packed.g ) * 2 - 1;
		float up = sqrt( saturate( 1 - dot( slope, slope ) ) );
		slope *= g_flNormalStrength;
		normal = normalize( slope.x * i.vTangentUWs + slope.y * i.vTangentVWs + up * normal );
	}

	float3 albedo = color.rgb;
	if ( g_flOverlay != 0 )
	{
		float3 scroll = float3( 1, 0.9, 1 ) * g_flOverlayScroll * g_flTime / 20;
		albedo = lerp( albedo, SampleWorld( g_tOverlay, position + scroll, worldNormal, g_flOverlayScale ).rgb * g_flOverlay, 0.1 );
	}
	albedo *= g_vMainColor * i.vVertexColor.rgb;

	float3 view = normalize( g_vCameraPositionWs - m.WorldPosition );
	float3 diffuse = g_vAmbient.a > 0
		? g_vAmbient.rgb + g_vAmbientUp * normal.z
		: AmbientLight::From( m.WorldPosition, i.vPositionSs, normal );
	float3 specular = 0;
	float facing = 1;

	float3 receiver = ComputeShadowReceiverNormal( m.WorldPosition );
	uint sunIndex = Light::Count( i.vPositionSs );
	for ( uint n = 0; n < Light::CountAll( i.vPositionSs ); n++ )
	{
		Light light = Light::From( m.WorldPosition, i.vPositionSs, n, 0, receiver );
		float angle = dot( normal, light.Direction );
		if ( n < sunIndex )
		{
			diffuse += light.Color * light.Attenuation * light.Visibility * saturate( angle );
			continue;
		}

		// Sunlight wraps around, and fades to the material's own shadow colour.
		float wrapped = angle * 0.5 + 0.5;
		float lit = lerp( 1, wrapped * lerp( 1, light.Visibility, wrapped * g_flShadowIntensity ), g_flShadowIntensity );
		diffuse += lerp( g_vShadowColor, light.Color, lit ) * (g_vHighlightColor + 0.2);

		float gloss = pow( saturate( dot( normal, normalize( view + light.Direction ) ) ), exp2( 17 * g_flGlossiness - 2 ) );
		gloss = smoothstep( 0, 1, saturate( (saturate( angle ) * gloss - 0.1) / max( 0.9 * g_flGlossSoftness, 0.0001 ) ) );
		specular += gloss * g_flGlossIntensity * g_vGlossColor * light.Color;
		facing = angle;
	}
	specular *= g_tGlossMask.Sample( g_sWrap, uv ).r;

	if ( any( g_vRimColor ) )
	{
		float rim = pow( 1 - saturate( dot( view, normal ) ), 1 - g_flRimUnfill );
		rim = smoothstep( 0, 1, saturate( (rim - 1.71) / (-1.41 * g_flRimSoftness - 0.01) ) );
		specular = max( specular, rim * g_vRimColor * facing );
	}

	#if S_TRANSLUCENT
		if ( !g_bFadeHighlights ) albedo *= m.Opacity;
	#endif
	float3 result = albedo * diffuse + max( specular, 0 );
	if ( g_flReflection != 0 )
	{
		// Roughness that gives the same mip of the environment as the game uses.
		float level = g_flReflectionRoughness * (1.7 - 0.7 * g_flReflectionRoughness) * 6 / 8;
		result += EnvMap::From( m.WorldPosition, i.vPositionSs, normal, level * level )
			* g_tReflectionMask.Sample( g_sWrap, uv ).r * g_flReflection;
	}
	result += g_tEmission.Sample( g_sWrap, uv ).rgb * g_vEmission;
	result = lerp( dot( result, float3( 0.2125, 0.7154, 0.0721 ) ), result, g_flSaturation );
	#if S_EYES
		result = clamp( result * EyeColor( i.vTextureCoords.xy ), 0, 0.75 );
	#endif
	if ( g_bOutline ) result = lerp( result, OutlineColor, Outline( i.vPositionSs.xy ) );
	#if S_TRANSLUCENT
		if ( g_bFadeHighlights ) result *= m.Opacity;
	#endif

	if ( g_bFogEnabled )
	{
		float3 fogged = Fog::Apply( m.WorldPosition, i.vPositionSs.xy, result );
		#if S_TRANSLUCENT
			fogged = lerp( result, fogged, m.Opacity );
		#endif
		result = fogged;
	}
	return float4( result, m.Opacity );
}
#endif

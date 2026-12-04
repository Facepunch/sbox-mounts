StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
#define CULL_MODE_ALREADY_SET
#include "sbox/pixel.slangh"
#if S_SOURCE_EYE_REFRACT && !S_MODE_DEPTH
#include "sbox/classes/light.slangh"
#endif
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );
SamplerState g_sSourceSclera < Attribute( "g_tSourceScleraSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sSourceEye < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( SourceSclera, Srgb, 8, "None", "_color", "Source 1", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( SourceIris, Srgb, 8, "None", "_color", "Source 1", Default4( 1, 1, 1, 0 ) );
Texture2D g_tSourceSclera < Channel( RGBA, Box( SourceSclera ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tSourceIris < Channel( RGBA, Box( SourceIris ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float3 g_vSourceEyeTint < Default3( 1, 1, 1 ); >;
float g_flSourceDilation < Default( 0.5 ); >;
#if S_SOURCE_EYE_REFRACT
CreateInputTexture2D( SourceCornea, Linear, 8, "None", "_cornea", "Source 1", Default4( 0.5, 0.5, 0, 0 ) );
Texture2D g_tSourceCornea < Channel( RGBA, Box( SourceCornea ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
CreateInputTexture2D( SourceEyeOcclusion, Srgb, 8, "None", "_occl", "Source 1", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSourceEyeOcclusion < Channel( RGBA, Box( SourceEyeOcclusion ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float g_flSourceParallax < Default( 0 ); >;
float g_flSourceCorneaBump < Default( 0 ); >;
float g_flSourceEyeRadius < Default( 0 ); >;
float g_flSourceEyeClip < Default( 0 ); >;
float3 g_vSourceEyeOcclusionColor < Default3( 1, 1, 1 ); >;
#endif

float4 SourceEyePs( PixelInput i ) : SV_Target0
{
	Material material = Material::Init( i );
	material.Normal = normalize( i.vNormalWs );
	material.Roughness = 0.15;
	#if S_SOURCE_EYE_REFRACT
		float2 corneaUv = i.vTextureCoords.zw;
		float sphereRadius = g_flSourceEyeRadius * i.vEyeCenterScale.w;
		if ( sphereRadius > 0 )
		{
			float3 ray = -CalculatePositionToCameraDirWs( material.WorldPosition );
			float3 delta = material.WorldPosition - i.vEyeCenterScale.xyz;
			float3 perpendicular = delta - dot( delta, ray ) * ray;
			float thickness = sphereRadius * sphereRadius - dot( perpendicular, perpendicular );
			if ( g_flSourceEyeClip > 0 ) clip( thickness );
			float3 hit = thickness > 0 ? perpendicular - ray * sqrt( max( 0, thickness ) ) : material.Normal * sphereRadius;
			corneaUv = 0.5 + float2( dot( hit, i.vEyeWorldU ), dot( hit, i.vEyeWorldV ) ) / i.vEyeCenterScale.w;
		}
		float4 cornea = g_tSourceCornea.Sample( g_sSourceEye, corneaUv );
		float2 offset = corneaUv * 0.5 - 0.25;
		// Use the projected iris axes, which rotate independently of the socket's mesh UVs.
		float2 dx = ddx( corneaUv ), dy = ddy( corneaUv );
		float det = dx.x * dy.y - dx.y * dy.x;
		float3 up = sign( det ) * (dy.x * ddx( material.WorldPosition ) - dx.x * ddy( material.WorldPosition ));
		float3 tangent = cross( i.vEyeCenterScale.w > 0 ? -i.vEyeWorldV : up, material.Normal );
		float3 irisLighting = 0;
		float noise = 0;
		if ( dot( tangent, tangent ) > 1e-12 )
		{
			tangent = normalize( tangent );
			float3 binormal = cross( material.Normal, tangent );
			float3 ray = -CalculatePositionToCameraDirWs( material.WorldPosition );
			float2 parallax = float2( -dot( tangent, ray ), dot( binormal, ray ) );
			parallax *= cornea.b * g_flSourceParallax / max( 1e-4, 1 - dot( material.Normal, ray ) );
			noise = g_tSourceIris.Sample( g_sSourceEye, 0.5 + offset + 0.5 * parallax ).a * 0.1;
			offset -= parallax;
			float2 bump = (cornea.rg - 0.5) * g_flSourceCorneaBump + noise;
			#if !S_MODE_DEPTH
				float3 irisNormal = normalize( float3( bump, 1 ) );
				irisNormal.xy *= -2.5;
				float3 receiverNormal = ComputeShadowReceiverNormal( material.WorldPosition );
				uint count = Light::Count( material.ScreenPosition );
				for ( uint index = 0; index < count; index++ )
				{
					Light light = Light::From( material.WorldPosition, material.ScreenPosition, index, material.LightmapUV, receiverNormal );
					float3 direction = float3( dot( tangent, light.Direction ), dot( binormal, light.Direction ), dot( material.Normal, light.Direction ) );
					float3 refracted = normalize( float3( direction.xy * 0.5, max( -direction.z, 0.5 ) ) );
					float facing = pow( abs( dot( irisNormal, refracted ) ), 6 ) * 0.5;
					float cone = pow( 1 - saturate( (-direction.z - 0.25) / 0.75 ), 4 );
					irisLighting += (cornea.a * facing * cone * light.Attenuation * light.Visibility) * light.Color;
				}
			#endif
			material.Normal = normalize( material.Normal + tangent * bump.x + binormal * bump.y );
		}
		float radius = saturate( length( offset ) / 0.2 );
		float dilation = saturate( g_flSourceDilation ) * 2.5 - 1.25;
		float2 uv = 0.5 + offset * lerp( 1.0, radius, dilation );
		// EyeRefract stores sclera in iris RGB; its alpha is corneal noise, not coverage.
		material.Albedo = (g_tSourceIris.Sample( g_sSourceEye, uv ).rgb + noise) * g_vSourceEyeTint;
		material.Emission = material.Albedo * irisLighting;
		float3 occlusion = g_tSourceEyeOcclusion.Sample( g_sSourceEye, i.vTextureCoords.xy ).rgb;
		material.Albedo *= lerp( g_vSourceEyeOcclusionColor, 1, occlusion );
	#else
		float4 sclera = g_tSourceSclera.Sample( g_sSourceSclera, i.vTextureCoords.xy );
		float4 iris = g_tSourceIris.Sample( g_sSourceEye, i.vTextureCoords.zw );
		material.Albedo = lerp( sclera.rgb, iris.rgb, iris.a ) * i.vVertexColor.rgb;
		material.Opacity = sclera.a;
	#endif
	return ShadingModelStandard::Shade( material );
}

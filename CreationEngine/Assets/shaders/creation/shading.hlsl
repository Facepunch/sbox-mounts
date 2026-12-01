#ifndef CREATION_SHADING_H
#define CREATION_SHADING_H

static const float Gamma = 2.2;

// Where the game clamps what's lit, as it stores colors that much darker than they're seen.
static const float Brightest = 1.2;

float3 ToGamma( float3 color ) { return pow( max( color, 0 ), 1 / Gamma ); }
float3 ToLinear( float3 color ) { return pow( max( color, 0 ), Gamma ); }

// The scene's only light probe, for what the engine doesn't give any: what reaches surfaces that face +X, +Y, +Z, -X, -Y and -Z.
Texture3D g_tCreationAmbient < Attribute( "CreationAmbient" ); SrgbRead( false ); >;
bool g_bCreationAmbient < Attribute( "HasCreationAmbient" ); Default( 0 ); >;

// Ambient light, in linear space.
float3 Ambient( Material m, float3 normal )
{
	if ( !g_bCreationAmbient || ProbeLight::UsesProbes() || DDGI::IsEnabled() )
		return AmbientLight::From( m.WorldPosition, m.ScreenPosition, normal );

	float3 weights = normal * normal;
	int3 sides = normal < 0 ? int3( 3, 4, 5 ) : int3( 0, 1, 2 );
	return g_tCreationAmbient.Load( int4( 0, 0, sides.x, 0 ) ).rgb * weights.x
		+ g_tCreationAmbient.Load( int4( 0, 0, sides.y, 0 ) ).rgb * weights.y
		+ g_tCreationAmbient.Load( int4( 0, 0, sides.z, 0 ) ).rgb * weights.z;
}

// What reaches a surface, in gamma space.
struct Received
{
	float3 Diffuse;
	float3 Specular;
	float Glossiness;

	// What only some surfaces make use of.
	#if S_SPECIAL
		// How far light wraps around them, and what does.
		float Softness;
		float3 Soft;
		// What comes from behind, as it's seen and as they face.
		float3 Rim;
		float3 Back;

		// Whether they're strands, such as hair, which shine along two other normals. The latter is tinted.
		bool HasStrands;
		float3 StrandNormal;
		float3 StrandTintedNormal;
		float3 StrandTint;
	#endif
	#if S_COVERED
		// How closely a reflection has to point at a light for it to glint.
		float Glint;
	#endif
	#if S_SPECIAL

		float ShineOfStrand( float3 normal, float3 direction, float3 halfway )
		{
			return pow( 1 - min( abs( dot( normal, direction ) - dot( normal, halfway ) ), 1 ), Glossiness );
		}
	#endif

	[mutating]
	void Add( Material m, float3 view, float3 direction, float3 color, float visibility, bool diffuse, bool specular, bool directional )
	{
		#if S_SPECIAL
			// The game has no shadows on any of this.
			if ( diffuse )
			{
				float facing = dot( m.Normal, direction );
				// Other lights only wrap so far that it can't be seen.
				if ( directional )
					Soft += color * saturate( smoothstep( 0, 1, (facing + Softness) / (1 + Softness) ) - smoothstep( 0, 1, facing ) );
				Rim += color * saturate( dot( view, -direction ) );
				Back += color * saturate( -facing );
			}
		#endif

		color *= visibility;
		float3 halfway = normalize( direction + view );
		if ( diffuse )
			Diffuse += color * saturate( dot( m.Normal, direction ) );

		#if S_SPECIAL
			if ( specular && HasStrands )
			{
				float3 shine = 0.7 * ShineOfStrand( StrandNormal, direction, halfway ) + StrandTint * ShineOfStrand( StrandTintedNormal, direction, halfway );
				Specular += color * shine * max( direction.z, 0 );
				specular = false;
			}
		#endif
		if ( specular )
			Specular += color * pow( saturate( dot( m.Normal, halfway ) ), Glossiness );
		#if S_COVERED
			if ( specular && dot( reflect( -view, m.Normal ), direction ) >= Glint )
				Specular += color * saturate( dot( m.Normal, halfway ) );
		#endif
	}
};

Received NothingReceived( float glossiness )
{
	Received received = (Received)0;
	received.Glossiness = glossiness;
	return received;
}

// How much of a light gets to a surface through the distance between them, in gamma space.
float Attenuation( float3 position, Light light )
{
	float attenuation = pow( max( light.Attenuation, 0 ), 1 / Gamma );
	if ( light.LightData.Type == LightType::LightTypeDirectional )
		return attenuation;

	float distance = saturate( length( light.LightData.GetPosition() - position ) / light.LightData.Radius );
	// Only the mount's own point lights have no quadratic falloff, as a fit to this for what isn't lit in gamma space.
	if ( light.LightData.QuadraticFalloff == 0 )
		return 1 - distance * distance;
	// Others would end in a hard edge.
	return attenuation * saturate( (1 - distance) * 4 );
}

// Skyrim adds everything up in gamma space, which shapes its shading as much as the lights do. Ambient light can come from
// elsewhere than the rest, and the lights that the mount places can be left out, as they are for grass.
void AddLights( inout Received received, Material m, float3 view, float3 ambientNormal, bool placed )
{
	// Shadow lookups use this, and need it from outside the loop.
	float3 receiver = normalize( m.GeometricNormal );

	uint count = Light::Count( m.ScreenPosition );
	for ( uint index = 0; index < count; index++ )
	{
		Light light = Light::From( m.WorldPosition, m.ScreenPosition, index, m.LightmapUV, receiver );
		if ( !placed && light.LightData.Type != LightType::LightTypeDirectional && light.LightData.QuadraticFalloff == 0 )
			continue;
		#if S_SPECIAL
			bool reaches = light.Attenuation > 0;
		#else
			bool reaches = light.Attenuation * light.Visibility > 0;
		#endif
		if ( reaches )
		{
			received.Add( m, view, light.Direction, ToGamma( light.Color ) * Attenuation( m.WorldPosition, light ), light.Visibility,
				light.LightData.IsDiffuseEnabled(), light.LightData.IsSpecularEnabled(), light.LightData.Type == LightType::LightTypeDirectional );
		}
	}

	// A sun that isn't baked isn't in that list.
	if ( g_DirectionalLightEnabled && !LightmappedLight::UsesLightmaps() && !ProbeLight::UsesProbes() )
	{
		float visibility = g_DirectionalLightCascadeCount > 0 ? DirectionalLightShadow::GetVisibility( m.WorldPosition, receiver, m.ScreenPosition ) : 1;
		received.Add( m, view, -g_DirectionalLightDirection.xyz, ToGamma( g_DirectionalLightColor.rgb ), visibility, true, true, true );
	}

	float occlusion = m.AmbientOcclusion;
	#if !S_TRANSLUCENT
		occlusion *= ScreenSpaceAmbientOcclusion::Sample( m.ScreenPosition );
	#endif
	received.Diffuse += ToGamma( Ambient( m, ambientNormal ) * occlusion );
}

Received Receive( Material m, float3 view, float glossiness, bool placed = true )
{
	Received received = NothingReceived( glossiness );
	AddLights( received, m, view, m.Normal, placed );
	return received;
}

// The color of the sun, in gamma space.
float3 Sunlight( Material m )
{
	if ( g_DirectionalLightEnabled && !LightmappedLight::UsesLightmaps() && !ProbeLight::UsesProbes() )
		return ToGamma( g_DirectionalLightColor.rgb );

	float3 color = 0;
	uint count = Light::Count( m.ScreenPosition );
	for ( uint index = 0; index < count; index++ )
	{
		Light light = Light::From( m.WorldPosition, m.ScreenPosition, index, m.LightmapUV, m.GeometricNormal );
		if ( light.LightData.Type == LightType::LightTypeDirectional )
			color += ToGamma( light.Color );
	}
	return color;
}

// What's lit of a surface, with its highlights on top.
float3 Combine( float3 color, float3 specular )
{
	return min( min( color, Brightest ) + specular, Brightest );
}

// What's seen of a color in gamma space, through tools and fog.
float4 Finish( Material m, Received received, float3 color, float3 specular )
{
	float4 result = float4( ToLinear( color ) + m.Emission, m.Opacity );
	if ( g_bWireframeMode )
		return g_vWireframeColor;
	if ( ToolsVis::WantsToolsVis() )
	{
		LightingTerms_t terms = InitLightingTerms();
		terms.vDiffuse = ToLinear( received.Diffuse );
		terms.vSpecular = ToLinear( received.Specular * specular );
		return ShadingModelStandard::DoToolsVis( result, m, terms );
	}
	if ( g_bFogEnabled )
		result.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, result.rgb );
	return result;
}

// A surface with nothing else to it.
float4 ShadeSimple( Material m, float3 specular, float glossiness )
{
	float3 view = CalculatePositionToCameraDirWs( m.WorldPosition );
	Received received = Receive( m, view, glossiness );
	return Finish( m, received, Combine( ToGamma( m.Albedo ) * received.Diffuse, received.Specular * specular ), specular );
}

#endif

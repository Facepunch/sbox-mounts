import sbox.surface.v1;

// Ocean surface shaded like the engine's water shader (water.shader): three layers of scrolling detail
// normals, dielectric Fresnel, screen-space reflection with the environment (probes/sky) filling misses,
// and the water BRDF with its 2% specular colour. Drawn as a plain mesh, so it costs one forward pass and
// no extra scene render. Deep/shallow colour and opacity by the depth of the scene behind the surface keep
// the shallows readable without showing where the map's sea floor ends.
SamplerState OceanFiltering < Filter( ANISOTROPIC ); MaxAniso( 8 ); >;
SamplerState OceanSkyFiltering < Filter( LINEAR ); AddressU( WRAP ); AddressV( WRAP ); AddressW( WRAP ); >;

[VertexLayout( VertexLayout.Standard )]
public struct TowerUniteOcean : ISurface
{
	[Feature] bool UseNormalMap;
	[Feature] bool UseSkyReflection;
	[Feature, TwoSided] bool UseTwoSided;

	Texture2D g_tNormal;
	TextureCube g_tSky;

	float g_flRoughness = 0.08;
	float g_flDetailScale = 800.0;
	float g_flDetailStrength = 0.2;
	float g_flDetailSpeed = 0.607;
	float3 g_vDeepColor = float3( 0.06, 0.175, 0.231 );
	float3 g_vShallowColor = float3( 0.125, 0.451, 0.468 );
	float g_flDeepIntensity = 1.0;
	float g_flShallowIntensity = 0.6;
	float g_flColorFadeDistance = 60.0;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float3 worldNormal = normalize( i.Normal );
		if ( UseNormalMap )
		{
			float2 slope = WaterBumpSlope( i, i.Position.xy );
			worldNormal = TransformNormal( normalize( float3( slope, 1.0 ) ), i.Normal, i.TangentU, i.TangentV );
		}
		o.Normal = worldNormal;
		// Widen roughness where the normal curves fast across pixels (water_surface.shader's WaveNormal),
		// so small unresolved ripples read as blur instead of sharp glints that change with the camera.
		float3 dx = ddx( worldNormal );
		float3 dy = ddy( worldNormal );
		float baseRoughness = max( g_flRoughness, 0.001 );
		o.Roughness = max( baseRoughness, pow( saturate( max( dot( dx, dx ), dot( dy, dy ) ) ), 0.333 ) );
		o.Metalness = 0;
		o.AmbientOcclusion = 1;

		float depth = max( 0.0, i.Position.z - i.ScenePosition.z );
		float deep = saturate( depth / max( g_flColorFadeDistance, 1.0 ) );
		o.Albedo = lerp( g_vShallowColor * g_flShallowIntensity, g_vDeepColor * g_flDeepIntensity, deep );
	}

	float2 WaterNormalTexel( SurfaceInput i, float2 uv )
	{
		// The game's water normal maps are soft; use their full range so ripples read at a distance.
		return i.Sample( g_tNormal, uv, OceanFiltering ).rg * 2 - 1;
	}

	// sbox/water/detail.slangh's WaterBumpSlope: each scale blends two equally weighted normals moving
	// against each other, three fixed axes, smaller layers scrolling slower in world space. A layer fades
	// out once a pixel covers more than a fraction of its texel, so distant water flattens instead of
	// shimmering as the camera moves.
	float2 WaterBumpSlope( SurfaceInput i, float2 point )
	{
		float strength = clamp( g_flDetailStrength, 0, 4 );
		if ( !( strength > 0 ) )
			return 0;

		float scale = clamp( g_flDetailScale, 1, 4096 );
		float detailTime = i.Time * g_flDetailSpeed;
		float2 directions[3] = { float2( 1, 0 ), float2( -0.5, 0.8660254 ), float2( -0.5, -0.8660254 ) };
		float weights[3] = { 0.6, 0.35, 0.15 };
		float2 phaseOffset = 0;
		float2 slope = 0;
		float totalWeight = 0;
		// World units covered by one pixel (the mesh uv is world xy / 1024).
		float footprint = max( length( i.UvDdx * 1024.0 ), length( i.UvDdy * 1024.0 ) );

		[unroll]
		for ( int layer = 0; layer < 3; layer++ )
		{
			float weight = weights[layer];
			float2 uv = ( point + phaseOffset ) / scale;
			float2 travel = directions[layer] * detailTime / sqrt( scale );
			float2 first = WaterNormalTexel( i, uv + travel );
			// Keep distortion small enough to avoid folding the dense texture features.
			float2 warp = first * ( 0.035 * weight );
			// Separate the phases so the two samples do not coincide at time zero.
			float2 second = WaterNormalTexel( i, uv - travel + float2( 0.37, 0.61 ) + warp );
			// Pixels per texel of this layer (the 512 texel normal map spans `scale` world units).
			float coverage = footprint * 512.0 / scale;
			float resolved = 1.0 - smoothstep( 2.5, 10.0, coverage );
			slope += ( first + second ) * ( weight * resolved );
			phaseOffset += warp * scale * weight * 0.4 * resolved;
			totalWeight += weight;
			scale *= 0.4;
		}
		return slope * ( strength * 0.3 ) / max( totalWeight, 0.001 );
	}

	float WaterFresnel( float cosine )
	{
		float eta = 1 / 1.333;
		float sinTransmitted2 = eta * eta * ( 1 - cosine * cosine );
		float transmitted = sqrt( 1 - sinTransmitted2 );
		float rs = ( eta * cosine - transmitted ) / max( eta * cosine + transmitted, 0.0001 );
		float rp = ( eta * transmitted - cosine ) / max( eta * transmitted + cosine, 0.0001 );
		return saturate( ( rs * rs + rp * rp ) * 0.5 );
	}

	// sbox/water/water_surface_shading.slang's WaterMirrorUv: screen-space reflections trace the mean
	// plane, so the wave ray reads the frame where the camera looks along that ray reflected through it.
	float2 WaterMirrorUv<L : ISurfaceLighting>( L lighting, float3 ray, float2 fallback, float3 meanNormal )
	{
		float4 projected = lighting.ProjectDirection( reflect( ray, meanNormal ) );
		return projected.w > 0.0001 ? projected.xy / projected.w * float2( 0.5, -0.5 ) + 0.5 : fallback;
	}

	// The lobe spreads the ray by about two alpha in the plane of incidence, which a grazing view stretches
	// into streaks down the screen far longer than any mip: tent-weighted taps along it, the mip covering
	// the narrow axis. Ported from the engine's WaterScreenReflection.
	float4 WaterScreenReflection<L : ISurfaceLighting>( L lighting, float3 view, float3 normal, float3 meanNormal, float roughness )
	{
		float3 ray = reflect( -view, normal );
		float2 uv = WaterMirrorUv( lighting, ray, lighting.ViewportUv(), meanNormal );
		float3 tilt = meanNormal - ray * dot( meanNormal, ray );
		tilt *= 2 * roughness * roughness * rsqrt( max( dot( tilt, tilt ), 1e-8 ) );
		float2 axis = WaterMirrorUv( lighting, normalize( ray + tilt ), uv, meanNormal ) - uv;
		float4 sum = 0;
		[unroll]
		for ( int tap = -2; tap <= 2; tap++ )
		{
			float4 screen = lighting.ScreenReflection( saturate( uv + axis * ( tap * 0.5 ) ), roughness );
			sum += float4( screen.rgb * screen.a, screen.a ) * ( 3 - abs( tap ) );
		}
		return float4( sum.rgb / max( sum.a, 1e-4 ), sum.a / 9 );
	}

	// Mirrors water.shader's WaterShade: engine lights and shadows, screen-space reflection with the
	// environment filling misses, Fresnel-corrected water BRDF, then the view's fog.
	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		// A surface with Shade is not evaluated by the engine: fill the output first.
		Evaluate( i, o );
		float3 view = normalize( i.View );
		float3 meanNormal = normalize( i.Normal );
		float3 normal = normalize( o.Normal );
		float roughness = max( o.Roughness, 0.001 );
		float cosine = saturate( dot( normal, view ) );
		float fresnel = WaterFresnel( cosine );

		float4 screen = WaterScreenReflection( lighting, view, normal, meanNormal, roughness );
		float captureWeight = saturate( screen.a );
		// The sky itself, not the scene's probes: the map-wide fallback probe is a single capture from the island's
		// centre, so reflecting it over the sea shows the captured terrain silhouette as a pale rectangular patch.
		// Screen-space reflections still supply the island and boats where they hit; the sky fills the rest.
		float3 env;
		if ( UseSkyReflection )
		{
			float skyMip = sqrt( saturate( roughness ) ) * 7.0;
			env = i.SampleLevel( g_tSky, reflect( -view, normal ), skyMip, OceanSkyFiltering ).rgb;
		}
		else
			env = lighting.Environment( normal, roughness );
		float3 reflection = screen.rgb + env * ( 1 - captureWeight );

		SurfaceLight light = lighting.LightMaterialWithSpecular( o, float3( 0.02037, 0.02037, 0.02037 ) );
		float3 diffuse = ( light.Diffuse * lerp( 1, light.DiffuseOcclusion, light.DirectDiffuseOcclusion )
			+ light.IndirectDiffuse * light.DiffuseOcclusion ) * light.DiffuseColor;
		float3 directSpecular = light.Specular * lerp( 1, light.SpecularOcclusion, light.DirectSpecularOcclusion );

		// Dielectric Fresnel reflection weight, applied to the screen-space/environment reflection.
		float3 indirectSpecular = reflection * fresnel * light.SpecularOcclusion;

		float3 color = diffuse + directSpecular + indirectSpecular + o.Emission;
		if ( lighting.FogEnabled() )
			color = lighting.Fog( color );
		color = lighting.VolumetricFog( color );

		// Next frame's screen-space reflections trace the mean plane, so the waves can't desync them.
		// The surface is opaque (like the engine's water) so it takes part in that trace: translucent
		// surfaces write no normals and reflections would be traced from whatever lies behind the sea.
		o.Normal = meanNormal;
		o.Roughness = max( g_flRoughness, 0.001 );
		return float4( color, 1 );
	}
}

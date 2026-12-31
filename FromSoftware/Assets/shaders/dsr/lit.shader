import sbox.surface.v1;

#include "sbox/classes/Decals.slangh"

// The surface has a texture of that name
typealias DecalTarget = Material;

public struct LitVaryings
{
	public float4 Color : COLOR0;
	public float4 BakedUv : TEXCOORD4;
}

/// Map, object and character surfaces: one or two layers of color, normal and material textures.
/// On maps they are lit by what the game's files have: a cube map of diffuse and one of specular light, which the sun's
/// shadow darkens, and ambient light from above and below. Fog, light scattering and tone mapping follow. How strong each
/// is was set by eye. Anywhere else they get the engine's own lighting.
[Stream( Stream.Color ), Stream( Stream.SecondaryUv ), Stream( Stream.VertexPaintBlend )]
public struct DsrLit : ISurface
{
	typealias Varyings = LitVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, Blend( BlendMode.Multiply )] bool Subtract;                  // stains, which take light away from what they are on
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool Water;
	[Feature] bool Snow;

	// Colors are mixed before they are made linear. The engine would do that for anything named color unless told not to.
	[Opacity, Srgb( false )] Texture2D Color;
	Texture2D Normal;
	Texture2D Material;
	[Srgb( false )] Texture2D Color2;
	Texture2D Normal2;
	Texture2D Material2;
	[Srgb( false )] Texture2D Baked;                                      // how much of the light from around reaches a surface
	float HasBaked;
	float SpecularColors;                                                  // whether the material map holds what is reflected and, in alpha, roughness
	float2 Edge = 0;                                                      // mist and shafts of light: the least cosine they are seen at, one over how far until they are full
	float Layers = 1;
	float Face;                                                            // whether it is one, whose bumps and skin color are laid out differently from its picture
	float FullBright;
	float Part = -1;                                                       // the number of the optional part it is of
	float VertexColors = 1;                                               // 0 for meshes that are not the game's: without colors they would be black
	float3 DiffuseTint = 1;
	float3 MetalTint = 1;
	float2 Drift = 0;                                                     // how far the textures move each second

	// Water, see Mtd.WaterLook
	float4 WaterColor = 0;
	float3 Fresnel = float3( 4, 0.1, 0.9 );
	float3 ReflectionTint = 1;
	float Mirrors;                                                        // whether it reflects the scene, instead of the captured surroundings
	float WaterDepth = 20;
	float3 RippleScales = 1;
	float3 RippleStrengths = 0;
	float4 RippleDrift = 0;
	float2 RippleDrift2 = 0;

	// Snow, see Mtd.SnowLook. Its height is in Material2, with the ripples of water as its layers, and its bumps in Normal2
	float3 SnowColor = 1;
	float3 SnowSurface = float3( 0.7, 0, 0.04 );
	float2 SnowCover = float2( 0.1, 10 );
	float SnowHeight = 0;
	float3 SnowBumps = float3( 7, 1, 1 );

	// For the whole map, from MapLighting
	[Attribute( "DsrLit" )] float MapLit = 0;
	[Attribute( "DsrDiffuse" )] TextureCube DiffuseCube;
	[Attribute( "DsrSmooth" )] TextureCube SmoothCube;                 // what smooth surfaces reflect
	[Attribute( "DsrRough" )] TextureCube RoughCube;
	[Attribute( "DsrDiffuseNext" )] TextureCube DiffuseCubeNext;
	[Attribute( "DsrSmoothNext" )] TextureCube SmoothCubeNext;
	[Attribute( "DsrRoughNext" )] TextureCube RoughCubeNext;
	[Attribute( "DsrCubeBlend" )] float CubeBlend = 0;
	[Attribute( "DsrTone" )] float4 Tone = float4( 1, 1, 1, 0 );       // exposure, how bright the view is on average, saturation
	[Attribute( "DsrContrast" )] float3 Contrast = 1;
	[Attribute( "DsrBrightness" )] float3 Brightness = 1;
	[Attribute( "DsrShadow" )] float4 Shadow = float4( 1, 0, 0, 0 );   // strength, start of the fade, one over its length, strength beyond it

	[Attribute( "DsrMeter" )] float Meter = 0;                         // whether to show how much light there is, for the exposure

	[Attribute( "DsrWallLight" )] float WallLight = 0;                 // the baked light of the walls and ground in view, on average

	[Attribute( "DsrHiddenParts" )] float4 HiddenParts = 0;            // a bit for each optional part, 16 in every number

	// For each object, from SurfaceLight
	[Attribute( "DsrShadowStrength" )] float ShadowStrength = 1;
	[Attribute( "DsrUnbaked" )] float Unbaked = 1;                     // how much brighter objects are that have no baked light
	[Attribute( "DsrMostLight" )] float MostLight = 2;                 // how bright what has no baked light may get once the eye is used to the dark
	[Attribute( "DsrEnvDiffuse" )] float3 EnvDiffuse = 1;
	[Attribute( "DsrEnvSpecular" )] float3 EnvSpecular = 1;
	[Attribute( "DsrSkyAmbient" )] float3 SkyAmbient = 0;
	[Attribute( "DsrGroundAmbient" )] float3 GroundAmbient = 0;
	[Attribute( "DsrFogColor" )] float4 AirColor = 0;                  // gamma space, and its density
	[Attribute( "DsrFogRange" )] float2 FogRange = 0;                  // start, one over the length
	[Attribute( "DsrScatterSun" )] float4 ScatterSun = 0;              // color, and how much of the effect to use
	[Attribute( "DsrScatterDirection" )] float4 ScatterDirection = 0;  // the way the light travels, and the eccentricity
	[Attribute( "DsrScatterRayleigh" )] float3 Rayleigh = 0;           // per unit
	[Attribute( "DsrScatterMie" )] float3 Mie = 0;
	[Attribute( "DsrReflectance" )] float3 Reflectance = 1;

	static const float PI = 3.14159265;

	// By eye: how strong baked light is, and how much of the sun's shadow is left where it is dark already
	static const float BakedStrength = 1.7;
	static const float ShadowOnDark = 0.35;

	// By eye: how bright metal is at least, next to what is not. It only mirrors what is around, which would leave it black where that is dark
	static const float LeastMirrored = 0.6;

	// Without the cube maps of a map there may be nothing at all to mirror, so there it keeps some of its own color
	static const float MostMetal = 0.7;

	/// How much light a stain takes away.
	static const float StainStrength = 3;

	// What white is in a texture of reflectance. Most stone there is about a sixth of white, which makes it the usual 4 percent
	static const float StrongestReflectance = 0.25;

	// Nearly every material darkens its color by this. Only the light of the maps is bright enough for that.
	static const float UsualTint = 0.6;

	float3 UnpackNormal( float2 xy )
	{
		xy = xy * 2 - 1;
		return float3( xy, sqrt( saturate( 1 - dot( xy, xy ) ) ) );
	}

	/// The game has Y up and is mirrored.
	static float3 ToGame( float3 v )
	{
		return float3( v.y, v.z, -v.x );
	}

	static float3 SpecularColor( SurfaceOutput o )
	{
		return lerp( o.Transmission, o.Albedo, o.Metalness );
	}

	static float Luminance( float3 c )
	{
		return dot( c, float3( 0.212673, 0.715152, 0.072175 ) );
	}

	static float3 Read( TextureCube cube, float3 direction )
	{
		return cube.SampleLevel( g_MaterialFiltering, direction, 0 ).rgb;
	}

	/// The light of the place, which is only mixed from two while it changes.
	float3 FromAround( float3 direction )
	{
		if ( CubeBlend >= 1 ) return Read( DiffuseCubeNext, direction );
		return lerp( Read( DiffuseCube, direction ), Read( DiffuseCubeNext, direction ), CubeBlend );
	}

	float3 Reflected( float3 direction, float level )
	{
		float3 next = lerp( Read( SmoothCubeNext, direction ), Read( RoughCubeNext, direction ), level );
		if ( CubeBlend >= 1 ) return next;
		return lerp( lerp( Read( SmoothCube, direction ), Read( RoughCube, direction ), level ), next, CubeBlend );
	}

	/// The light from everywhere around, before shadows.
	float3 Environment( SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		float3 specular = SpecularColor( o );
		float facing = saturate( dot( o.Normal, i.View ) );
		float3 mirrored = reflect( -i.View, o.Normal );
		// Rough surfaces mostly reflect what they face
		float3 direction = ToGame( lerp( mirrored, o.Normal, o.Roughness * o.Roughness ) );
		float3 up = ToGame( o.Normal );

		// The rougher, the blurrier. The two cube maps are the fourth and the sixth of eight levels
		float level = smoothstep( 0.2, 0.8, o.Roughness );
		float3 diffuse = FromAround( up );
		float3 reflection = max( Reflected( direction, level ) * EnvSpecular, ( diffuse * EnvDiffuse + lerp( GroundAmbient, SkyAmbient, o.Normal.z * 0.5 + 0.5 ) ) * LeastMirrored * o.Metalness );

		// Reflections of what is below the surface
		float horizon = smoothstep( -0.5, 0.2, dot( mirrored, i.Normal ) );

		// How much a rough surface reflects: the approximation in "Physically Based Shading on Mobile", Brian Karis, 2014
		float4 r = o.Roughness * float4( -1, -0.0275, -0.572, 0.022 ) + float4( 1, 0.0425, 1.04, -0.04 );
		float a = min( r.x * r.x, exp2( -9.28 * facing ) ) * r.x + r.y;
		float2 brdf = float2( -1.04, 1.04 ) * a + r.zw;
		float edge = min( 1, dot( specular, 0.33 ) * 50 );

		return diffuse * EnvDiffuse * o.Albedo * ( 1 - o.Metalness )
			+ reflection * horizon * ( specular * brdf.x + edge * brdf.y );
	}

	/// How far away what is behind this pixel is, along its view ray. The engine's ScenePosition takes the depth buffer
	/// the wrong way around, which puts it right before the camera. The other way around is the larger of the two.
	static float DistanceBehind( SurfaceInput<Varyings> i )
	{
		float3 ray = i.ScenePosition - i.Camera;
		float along = dot( normalize( ray ), i.CameraDirection );
		float given = 1 / max( length( ray ) * along, 0.0001 );
		float other = i.ProjectionToView[3].z + 2 * i.ProjectionToView[3].w - given;
		return 1 / ( max( min( given, other ), 0.000001 ) * along );
	}

	/// Water is seen through where it is shallow or looked at from above, and reflects the more the flatter it is looked at.
	void EvaluateWater( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 slope = ( i.Sample( Normal, i.Uv * RippleScales.x + RippleDrift.xy * i.Time ).rg * 2 - 1 ) * RippleStrengths.x
			+ ( i.Sample( Normal, i.Uv * RippleScales.y + RippleDrift.zw * i.Time ).rg * 2 - 1 ) * RippleStrengths.y
			+ ( i.Sample( Normal, i.Uv * RippleScales.z + RippleDrift2 * i.Time ).rg * 2 - 1 ) * RippleStrengths.z;
		o.Normal = i.ToWorld( normalize( float3( slope, 1 ) ) );
		o.Roughness = 0.08;
		o.Metalness = 0;
		o.Albedo = pow( abs( WaterColor.rgb ), 2.2 );

		// How far below the surface the ground is, straight down
		float depth = max( 0, DistanceBehind( i ) - length( i.Position - i.Camera ) ) * abs( dot( i.View, i.Normal ) );
		float shore = saturate( depth / 3 );
		float deep = WaterColor.a * saturate( depth / WaterDepth );
		float facing = saturate( dot( o.Normal, i.View ) );
		float mirror = saturate( Fresnel.y + Fresnel.z * pow( 1 - facing, max( Fresnel.x, 0.001 ) ) ) * shore;
		float hidden = 1 - ( 1 - deep ) * ( 1 - mirror );
		o.Opacity = hidden * i.Varyings.Color.a;
		o.Fog = MapLit == 0;
		if ( MapLit == 0 ) return;

		float3 up = ToGame( o.Normal );
		float3 bounced = reflect( -i.View, o.Normal );
		bounced.z = abs( bounced.z );
		float3 direction = ToGame( bounced );
		float3 light = FromAround( up ) * EnvDiffuse + SkyAmbient;
		float3 sky = lerp( Read( SmoothCube, direction ), Read( SmoothCubeNext, direction ), CubeBlend ) * pow( ReflectionTint, 2.2 );
		// These should reflect the scene itself. The captured surroundings, half as bright as the view is, come close
		if ( Mirrors > 0 )
		{
			float3 around = FromAround( direction );
			sky *= 0.5 * saturate( Tone.y / max( Luminance( around ), 0.0001 ) );
		}
		o.Emission = ( o.Albedo * light * deep * ( 1 - mirror ) + sky * mirror ) / max( hidden, 0.001 );
		o.DiffuseScale = 0;
		o.SpecularScale = 0;
		o.Specular = false;
		o.ScreenReflections = false;
		o.Albedo = 0;
	}

	float SnowLevel( SurfaceInput<Varyings> i, float2 uv )
	{
		float3 layers = float3(
			i.Sample( Material2, uv * RippleScales.x + RippleDrift.xy * i.Time ).g,
			i.Sample( Material2, uv * RippleScales.y + RippleDrift.zw * i.Time ).g,
			i.Sample( Material2, uv * RippleScales.z + RippleDrift2 * i.Time ).g );
		return dot( layers, RippleStrengths ) * i.Varyings.Color.a;
	}

	/// How much of the ground the snow hides.
	float SnowShare( float level )
	{
		return smoothstep( 0, 1, ( level - SnowCover.x ) * SnowCover.y );
	}

	float3 SnowNormal( SurfaceInput<Varyings> i, float level )
	{
		// How steep it is, from its height a few pixels further. The texture's size in the world comes from how both change on screen
		float2 acrossUv = ddx( i.Uv ), downUv = ddy( i.Uv );
		float3 across = ddx( i.Position ), down = ddy( i.Position );
		float size = sqrt( length( cross( across, down ) ) / max( abs( acrossUv.x * downUv.y - acrossUv.y * downUv.x ), 1e-10 ) );
		float step = max( 3 * max( length( acrossUv ), length( downUv ) ), 0.0005 );
		float2 rise = float2( SnowLevel( i, i.Uv + float2( step, 0 ) ), SnowLevel( i, i.Uv + float2( 0, step ) ) ) - level;
		rise *= SnowHeight / max( step * size, 0.01 );
		// No steeper than about 40 degrees, however high it is
		rise /= sqrt( 1 + dot( rise, rise ) / ( 0.85 * 0.85 ) );
		float2 bumps = ( i.Sample( Normal2, i.Uv * SnowBumps.x ).rg * 2 - 1 ) * SnowBumps.y;
		return normalize( float3( bumps - rise, 1 ) );
	}

	/// What is hidden shrinks to a point, for shadows too.
	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		int part = (int)Part;
		if ( part >= 0 && ( (uint)HiddenParts[part / 16] >> ( part % 16 ) & 1 ) != 0 ) v.Position = v.ObjectOrigin;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		if ( Water )
		{
			EvaluateWater( i, o );
			return;
		}

		float2 whole = i.Uv;
		float level = 0;
		float3 snowNormal = float3( 0, 0, 1 );
		if ( Snow )
		{
			level = SnowLevel( i, i.Uv );
			snowNormal = SnowNormal( i, level );
			i.Uv *= SnowBumps.z;
		}

		i.Uv += Drift * i.Time;
		float4 vertex = VertexColors > 0 ? i.Varyings.Color : 1;
		float2 spread = i.Uv;
		if ( Face > 0 ) i.Uv = i.Uv2;
		float4 color = i.Sample( Color, i.Uv );
		float3 normal = UnpackNormal( i.Sample( Normal, spread ).rg );
		if ( Face > 0 ) color.rgb = saturate( color.rgb * i.Sample( Color2, spread ).rgb * 2 );
		float4 material = i.Sample( Material, i.Uv );

		if ( Layers > 1 )
		{
			float blend = vertex.a;
			color.rgb = lerp( color.rgb, i.Sample( Color2, i.Uv2 ).rgb, blend );
			normal = lerp( normal, UnpackNormal( i.Sample( Normal2, i.Uv2 ).rg ), blend );
			material = lerp( material, i.Sample( Material2, i.Uv2 ), blend );
			vertex.a = 1;
		}

		// Of two kinds of materials, one has roughness, metal, reflectance and occlusion. The other has the color that is reflected, and roughness
		float3 reflected = pow( saturate( material.rgb * MetalTint ), 2.2 );
		if ( SpecularColors > 0 ) material = float4( material.a, 0, 0, 1 );

		if ( !Snow ) color.rgb *= vertex.rgb;
		if ( FullBright == 0 ) color.rgb *= lerp( DiffuseTint, MetalTint, material.g );
		if ( MapLit == 0 && FullBright == 0 ) color.rgb = saturate( color.rgb / UsualTint );
		o.Albedo = pow( abs( color.rgb ), 2.2 );
		if ( MapLit == 0 && SpecularColors > 0 )
		{
			// The engine only knows the first kind
			material.g = saturate( Luminance( reflected ) * 2 - 0.1 );
			o.Albedo = lerp( o.Albedo, reflected, material.g );
		}

		if ( Snow )
		{
			float share = SnowShare( level );
			normal = lerp( normal, snowNormal, share );
			material = lerp( material, float4( SnowSurface.xy, 0, 1 ), share );
			i.Uv = whole;
			o.Albedo = lerp( o.Albedo, pow( SnowColor, 2.2 ), share );
		}

		o.Normal = i.ToWorld( normalize( normal ) );
		o.Roughness = clamp( material.r, 0.08, 1 );
		o.Metalness = MapLit == 0 ? min( material.g, MostMetal ) : material.g;
		o.Opacity = Translucent || AdditiveBlend || Subtract ? color.a * vertex.a : 1;
		// A hard cut: leaves are thin enough that partly covered pixels would show through as specks
		if ( AlphaTest ) o.Coverage = color.a < 0.5 ? 0 : 1;
		o.Additive = AdditiveBlend;
		if ( Edge.y != 0 ) o.Opacity *= saturate( ( abs( dot( o.Normal, i.View ) ) - Edge.x ) * Edge.y );
		o.Unlit = FullBright > 0;
		o.Fog = FullBright == 0 && !Subtract;
		if ( MapLit == 0 ) return;

		// The engine only adds up the other lights, through Light
		o.Fog = false;
		if ( FullBright > 0 )
		{
			// Skies are far brighter than white
			o.Emission = o.Albedo * pow( DiffuseTint, 2.2 );
			if ( Edge.y != 0 )
			{
				float3 up = ToGame( o.Normal );
				o.Emission *= FromAround( up ) * EnvDiffuse + lerp( GroundAmbient, SkyAmbient, o.Normal.z * 0.5 + 0.5 );
			}

			o.Albedo = 0;
			return;
		}

		o.DiffuseScale = 0;
		o.SpecularScale = 0;
		o.Specular = false;
		o.ScreenReflections = false;
		WithDecals( i, o );
		o.Albedo *= material.a;
		o.AmbientOcclusion = material.a;
		o.Emission = lerp( GroundAmbient, SkyAmbient, o.Normal.z * 0.5 + 0.5 ) * o.Albedo * ( 1 - o.Metalness ) * ( HasBaked == 0 ? max( 1, LightHere() ) : 1 )
			+ Environment( WithReflectance( o, i ), i ) * o.AmbientOcclusion * BakedLight( i );
	}

	/// Bullet holes, scorch marks, blood and whatever else is stuck to it. The engine adds them after this, when the light around is already in.
	void WithDecals( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		DecalTarget m = DecalTarget::Init();
		m.Albedo = o.Albedo;
		m.Normal = o.Normal;
		m.Roughness = o.Roughness;
		m.Metalness = o.Metalness;
		m.ScreenPosition = i.ScreenPosition;
		Decals::Apply( i.Position, m );
		// What glows by itself is left to the engine
		o.Albedo = m.Albedo;
		o.Normal = m.Normal;
		o.Roughness = m.Roughness;
		o.Metalness = m.Metalness;
	}

	/// Rooms get darker by their baked light, and the eye opens up for that. What has none would shine in them.
	float LightHere()
	{
		float light = Luminance( EnvDiffuse + ( SkyAmbient + GroundAmbient ) * 0.5 ) * Unbaked * Tone.x;
		return Unbaked * min( 1, MostLight / max( light, 0.001 ) );
	}

	float3 BakedLight( SurfaceInput<Varyings> i, float shadow = 1 )
	{
		// Never darker than the walls next to it
		if ( HasBaked == 0 ) return shadow * max( LightHere(), min( Unbaked, WallLight ) );
		// The baked light has shadows of its own, which should not be darkened a second time
		float3 baked = pow( saturate( i.Sample( Baked, i.Varyings.BakedUv.xy ).rgb ), 2.2 );
		return baked * BakedStrength * lerp( 1, shadow, lerp( ShadowOnDark, 1, saturate( Luminance( baked ) * 2 ) ) );
	}

	SurfaceOutput WithReflectance( SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		float4 material = i.SampleLevel( Material, Snow ? i.Uv * SnowBumps.z : i.Uv, 2 );
		if ( Layers > 1 ) material = lerp( material, i.SampleLevel( Material2, i.Uv2, 2 ), i.Varyings.Color.a );
		o.Transmission = SpecularColors > 0 ? pow( saturate( material.rgb * MetalTint ), 2.2 ) : saturate( material.b * StrongestReflectance * Luminance( MetalTint ) ) * o.AmbientOcclusion;
		if ( Snow ) o.Transmission = lerp( o.Transmission, SnowSurface.z, SnowShare( SnowLevel( i, i.Uv ) ) );
		return o;
	}

	/// Lights of the engine are made for a screen where 1 is white. Here white is at about 6, dark colors come out darker still, and
	/// materials are tinted for the light of the maps, so they need this much more. MapLamp takes it from our own.
	static const float LampStrength = 16;

	/// The sun only casts shadows on the environment. Lamps, explosions and the like add to it.
	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( MapLit == 0 || FullBright > 0 || Water ) return 0;
		float facing = dot( o.Normal, light.Direction );

		if ( light.Sun )
		{
			// Without a shadow nothing is taken away
			if ( light.Visibility >= 1 ) return 0;

			// The light around already has the sun in it, so its shadows take some away
			float strength = lerp( Shadow.x, Shadow.w, saturate( ( i.ViewDistance - Shadow.y ) * Shadow.z ) );
			return Environment( WithReflectance( o, i ), i ) * o.AmbientOcclusion * ( BakedLight( i, 1 - ShadowStrength * strength * ( 1 - light.Visibility ) ) - BakedLight( i ) );
		}

		facing = saturate( facing );
		float3 middle = normalize( light.Direction + i.View );
		float a = o.Roughness * o.Roughness;
		float nh = saturate( dot( o.Normal, middle ) ), nv = saturate( abs( dot( o.Normal, i.View ) ) );
		// GGX: "Microfacet Models for Refraction through Rough Surfaces", Walter et al., 2007. How much of it is hidden: "PBR Diffuse
		// Lighting for GGX+Smith Microsurfaces", Earl Hammon, 2017. How it grows at the edges: "An Inexpensive BRDF Model for
		// Physically-based Rendering", Christophe Schlick, 1994
		float d = a / ( nh * nh * ( a * a - 1 ) + 1 );
		float seen = 0.5 / max( lerp( 2 * facing * nv, facing + nv, a ), 0.05 );
		float3 color = SpecularColor( WithReflectance( o, i ) );
		float3 specular = ( color + ( 1 - color ) * pow( 1 - saturate( dot( i.View, middle ) ), 5 ) ) * d * d * seen;
		return ( o.Albedo * ( 1 - o.Metalness ) + specular ) * light.Color * light.Attenuation * light.Visibility * facing * LampStrength / Tone.x;
	}

	/// By eye: the most that the air in front of something glows towards the sun.
	#define HIDDEN_SUN 3

	/// Fog and the light scattered by the air. Their colors in the tables are for the screen, so they are mixed as such.
	float3 Air( float3 color, SurfaceInput<Varyings> i )
	{
		float distance = length( i.Camera - i.Position );
		color = pow( max( color, 0 ), 1 / 2.2 );

		// Fog that starts behind the camera would cover even what is right in front of it, so most of it only gathers over the first metres
		float fog = saturate( ( distance - FogRange.x ) * FogRange.y ) * ( 1 - 0.6 * exp( -distance / 700 ) );
		color = lerp( color, AirColor.rgb, fog * AirColor.a );

		float3 beta = Rayleigh + Mie;
		float3 through = exp( -beta * distance );
		float along = dot( i.View, ScatterDirection.xyz );
		// The phase functions of Rayleigh, and of "Diffuse radiation in the Galaxy", Henyey and Greenstein, 1941, a bit stronger by eye
		float g = min( ScatterDirection.w, 0.97 );
		float forward = ( 1 - g * g ) / pow( max( 1 + g * g - 2 * g * along, 0.0001 ), 1.5 );

		// Whatever is in front of the sky hides the sun, and the air before it lies in its shadow. It keeps a glow, but no sun of its own
		forward = lerp( HIDDEN_SUN * ( 1 - exp( -forward / HIDDEN_SUN ) ), forward, saturate( ( distance - 40000 ) / 30000 ) );
		float3 phase = Rayleigh * ( 3 / ( 16 * PI ) ) * ( 1 + along * along ) + Mie * ( 1.6 / ( 4 * PI ) ) * forward;
		float3 scattered = phase / max( beta, 1e-9 ) * ( 1 - through ) * ScatterSun.rgb;
		color = lerp( color, color * through * Reflectance + scattered, ScatterSun.a );
		return pow( max( color, 0 ), 2.2 );
	}

	/// Our own tone mapping curve: a soft start, and white at about 6. AreaLight has the same.
	static float3 Filmic( float3 x )
	{
		return saturate( 1.25 * x * ( x + 0.3 ) / ( x * ( x + 1.65 ) + 1.3 ) );
	}

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		if ( Subtract )
		{
			// The game subtracts from a picture of common brightness. This takes the same share of any, by eye
			if ( Meter > 0 ) return 1;
			return float4( SrgbGammaToLinear( saturate( 1 - pow( max( o.Albedo, 0 ), 1 / 2.2 ) * o.Opacity * StainStrength ) ), 1 );
		}

		if ( MapLit == 0 ) return shaded;
		float3 color = AdditiveBlend ? shaded.rgb : Air( shaded.rgb, i );

		if ( Meter > 0 )
		{
			// See MapLighting.Measure. What is added to the view would count too much
			if ( AdditiveBlend ) return 0;
			float bright = saturate( ( log2( max( Luminance( color ), 1e-6 ) ) + 12 ) / 16 );

			// Red is the baked light. Nothing stands for a surface that has none
			float baked = HasBaked == 0 || FullBright > 0 ? 0 : clamp( sqrt( Luminance( BakedLight( i ) ) / BakedStrength ), 0.01, 1 );
			return float4( SrgbGammaToLinear( float3( baked, bright, bright ) ), shaded.a );
		}

		color *= Tone.x;
		color = pow( Filmic( color ), 1 / 2.2 );
		color = ( color * Brightness - 0.5 ) * Contrast + 0.5;
		color = lerp( Luminance( color ), color, Tone.z );
		return float4( SrgbGammaToLinear( saturate( color ) ), shaded.a );
	}
}

// Hedgehog Engine (Sonic Generations) materials on s&box's standard lighting.
// Each F_TYPE mirrors one family of the game's shader-list (Common_*, ChrSkin_*, IgnoreLight_*...);
// the per-family math follows the material breakdown in GenerationsRaytracing by Skyth.
import sbox.surface.v1;
#include "sbox/classes/light.slangh"
#include "sbox/classes/screen_space_ambient_occlusion.slangh"

// F_TYPE's values past Common; must agree with the table in MaterialLoader.cs
#define TYPE_BLEND 1
#define TYPE_CHR_SKIN 2
#define TYPE_CHR_EYE 3
#define TYPE_IGNORE_LIGHT 4
#define TYPE_LUMINESCENCE 5
#define TYPE_FALLOFF 6
#define TYPE_RING 7
#define TYPE_ENM_EMISSION 8
#define TYPE_METAL 9
#define TYPE_WATER 10
#define TYPE_SKY 11

#define SKY_RADIUS 120000.0 // inches; Generations' domes are ~3 km across
#define SUN_BAKE_INDEX 0 // StageLoader.SunIndex

[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState GISampler;

// Normal maps are DXT5nm-style: x lives in alpha (x *= w also passes plain RGB maps whose alpha is 1).
float3 DecodeNormalMap( float4 value )
{
	value.x *= value.w;
	float2 xy = value.xy * 2 - 1;
	return float3( xy, sqrt( abs( 1 - dot( xy, xy ) ) ) );
}

float Fresnel( float f0, float cosTheta )
{
	return lerp( f0, 1.0, pow( saturate( 1.0 - cosTheta ), 5.0 ) );
}

// Generations' 2D reflection maps are dual paraboloids laid side by side, looked up in its Y-up world space.
float2 EnvMapTexCoord( float3 eye, float3 normalWs )
{
	float3 r = reflect( -eye, normalWs );
	r = float3( r.y, r.z, r.x ); // s&box (Z-up) to Hedgehog (Y-up)
	float3 v = r.z >= 0 ? float3( -r.x, -r.y, r.z ) : float3( r.x, -r.y, -r.z );
	float side = r.z >= 0 ? 0.5 : 0;
	return float2( ( v.x / ( v.z + 1 ) + 1 ) * 0.25 + side, ( v.y / ( v.z + 1 ) + 1 ) * 0.5 );
}

public struct HedgehogVaryings
{
	public float4 Color : COLOR0; // the mesh's vertex colour
}

// What a material's textures and parameters make of a pixel, before lighting
struct HedgehogPixel
{
	float3 Albedo;
	float Alpha;
	float3 Normal;
	float3 Emission;       // self-lit terms, and under baked GI the indirect light on the albedo
	float3 Specular;       // Blinn-Phong: the specular colour with its masks and tint,
	float SpecularGloss;   // its exponent,
	float SpecularLevel;   // its strength
	float Reflectance;     // and its Fresnel reflectance facing the light
	float SunShadow;       // the sun's baked shadow
}

// The second uv set holds the terrain's GI atlas coordinates.
[Stream( Stream.Color ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" )]
public struct Hedgehog : ISurface
{
	typealias Varyings = HedgehogVaryings;

	// The features are values of the material, read by plain branches: one compiled shader draws every family.
	[Feature, Range( 0, 11 ), Group( "Hedgehog" ),
		Options( "Common | Blend | Chr Skin | Chr Eye | Ignore Light | Luminescence | Falloff | Ring | Enemy Emission | Metal | Water | Sky" )] int Type;
	// F_GI: terrain lit by its GI atlas page; a specialization constant, so each side's pipeline drops the other's lighting.
	// Everything else can fade out (HedgehogFade), so it keeps its pixel stage in the depth and shadow passes, where the
	// fade cuts the same holes as in the colour pass.
	[Feature, Specialize, ParameterKey( "GI" ), Range( 0, 1 ), AlphaTestMap( true, false ), Group( "Hedgehog" )] int Baked;
	[Feature, Group( "Hedgehog" )] bool SpecularTexture;
	[Feature, Group( "Hedgehog" )] bool GlossTexture;
	[Feature, Group( "Hedgehog" )] bool OpacityTexture;
	[Feature, Range( 0, 1 ), AlphaTestMap( true ), Group( "Transparency" )] int AlphaTest;
	[Feature, Blend( BlendMode.Alpha ), Group( "Transparency" )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb] Texture2D Diffuse;
	[Srgb] Texture2D Diffuse2;
	[Srgb] Texture2D Specular;
	[Srgb] Texture2D Specular2;
	[Srgb( false )] Texture2D Gloss;
	[Srgb( false )] Texture2D Gloss2;
	[Srgb( false )] Texture2D Normal;
	[Srgb( false )] Texture2D Normal2;
	[Srgb] Texture2D Reflection;
	[Srgb( false )] Texture2D Opacity;
	[Srgb] Texture2D Displacement;
	[Srgb( false )] Texture2D GI;

	[ParameterKey( "Diffuse" )] float4 DiffuseColor = float4( 1, 1, 1, 1 );
	float4 Ambient = float4( 1, 1, 1, 0 );
	[ParameterKey( "Specular" )] float4 SpecularColor = float4( 0.9, 0.9, 0.9, 0 );
	float4 Emissive;
	float4 PowerGlossLevel = float4( 50, 0.1, 0.01, 0 );
	float4 OpacityReflection = float4( 1, 0, 0, 0 );
	float4 LuminanceRange;
	float4 FalloffParam;
	float4 ChrEmissionParam;
	float4 EmissionParam = float4( 0, 0, 0, 1 );
	float HasEmissionMap;
	float4 WaterParam = float4( 1, 0.5, 0, 8 );
	float4 EyeHighLightColor = float4( 1, 1, 1, 0 );
	float4 EyeHighLightPosition; // head bone space, metres, Hedgehog axes
	float EyeSide; // 0 left eye, 1 right eye: which half of HedgehogEyeOffset this material reads
	float4 UvOffset; // xy: the material's .uv-anim scroll, set each frame by MaterialAnimator
	float AlphaTestReference = 0.5;

	[Attribute( "HedgehogSkyFollowY" )] float SkyFollowY = 1;
	[Attribute( "HedgehogSkyIntensity" )] float SkyIntensity = 1; // m_skyIntensityScale

	// Per character, from HedgehogCharacter: the head bone's world transform (the eye highlight hangs off it), the eyes'
	// UV offsets from the current motion's .uv-anim (left xy, right zw), and the scene's rim light for skin falloff.
	[Attribute( "HedgehogHeadPosition" )] float3 HeadPosition;
	[Attribute( "HedgehogHeadAxisX" )] float3 HeadAxisX = float3( 1, 0, 0 );
	[Attribute( "HedgehogHeadAxisY" )] float3 HeadAxisY = float3( 0, 1, 0 );
	[Attribute( "HedgehogHeadAxisZ" )] float3 HeadAxisZ = float3( 0, 0, 1 );
	[Attribute( "HedgehogHasHead" )] float HasHead;
	[Attribute( "HedgehogEyeOffset" )] float4 EyeOffset;
	// The game feeds rim light from its scene lighting; one tunable colour stands in for it.
	[Attribute( "HedgehogRimLight" )] float3 RimLight = float3( 0.35, 0.38, 0.45 );
	[Attribute( "HedgehogFade" )] float Fade = 1; // 1 shown, 0 gone (characters fading out on death)

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		// Sky domes follow the camera like the game draws them, scaled past the stage as sky.shader scales its box. Up and
		// down they follow only m_skyFollowUpRatioY of it: ghz200's is 0, so its painted sea horizon holds still.
		if ( Type == TYPE_SKY )
		{
			float3 anchor = float3( v.Camera.xy, v.Camera.z * SkyFollowY );
			v.Position = anchor + v.ObjectPosition * ( ( g_flNearPlane + g_flFarPlane ) / SKY_RADIUS );
		}
	}

	HedgehogPixel Read( SurfaceInput<Varyings> i )
	{
		HedgehogPixel p = {};
		p.Normal = i.Normal;
		float2 uv = i.Uv + UvOffset.xy;
		if ( Type == TYPE_CHR_EYE ) uv += EyeSide > 0.5 ? EyeOffset.zw : EyeOffset.xy;
		float3 eye = i.View;
		float4 vertexColor = i.Varyings.Color;

		// Water scrolls its decal and its two normal layers vertically.
		float2 scroll = Type == TYPE_WATER ? WaterParam.xy * i.Time * 0.08 : float2( 0, 0 );
		float2 uv1 = uv + float2( 0, scroll.x );
		float2 uv2 = uv + float2( 0, scroll.y );

		float4 diffuse = i.Sample( Diffuse, uv1 );
		float4 specularMap = i.Sample( Specular, uv );
		float4 glossMap = i.Sample( Gloss, uv );
		float4 normalMap = i.Sample( Normal, uv1 );
		float3 displacement = i.Sample( Displacement, uv ).rgb;
		float opacity = i.Sample( Opacity, uv ).x;

		// Sky layers are diffuse times vertex colour.
		if ( Type == TYPE_SKY )
		{
			float4 sky = diffuse * vertexColor;
			p.Albedo = sky.rgb * SkyIntensity;
			p.Alpha = sky.a * ( OpacityTexture ? opacity : 1 );
			return p;
		}

		if ( Type == TYPE_BLEND )
		{
			// The second layer fades in by the opacity map, or vertex red without one.
			float blend = OpacityTexture ? opacity : vertexColor.x;
			diffuse = lerp( diffuse, i.Sample( Diffuse2, uv ), blend );
			specularMap = lerp( specularMap, i.Sample( Specular2, uv ), blend );
			glossMap = lerp( glossMap, i.Sample( Gloss2, uv ), blend );
			normalMap = lerp( normalMap, i.Sample( Normal2, uv ), blend );
			vertexColor = 1;
			opacity = 1;
		}

		float3 albedo = DiffuseColor.rgb * diffuse.rgb;
		float alpha = OpacityReflection.x * diffuse.a; // the diffuse parameter's alpha is always 0
		if ( Type != TYPE_RING )
		{
			albedo *= vertexColor.rgb;
			if ( Type != TYPE_CHR_EYE ) alpha *= vertexColor.a; // eyes keep a specular mask in vertex alpha, not opacity
		}
		if ( OpacityTexture ) alpha *= opacity;

		float3 specular = SpecularColor.rgb;
		float3 specularTint = 1;
		float specularGloss = PowerGlossLevel.y * 500;
		float specularLevel = PowerGlossLevel.z * 5;
		float reflectance = 0.4;
		float3 normalTs = DecodeNormalMap( normalMap );

		if ( Type == TYPE_CHR_EYE )
		{
			// Eyes pack two normals (iris in xy, cornea in zw) and gloss/specular masks in the gloss map.
			normalTs = DecodeNormalMap( float4( normalMap.zw, 0, 1 ) );
			specular *= glossMap.y * vertexColor.a;
			specularGloss *= glossMap.y;
			reflectance = 0.3;
		}
		else
		{
			if ( SpecularTexture )
				specularTint = specularMap.rgb * ( Type == TYPE_RING ? float3( 1, 1, 1 ) : vertexColor.rgb );
			if ( GlossTexture )
			{
				specular *= glossMap.x;
				specularGloss *= glossMap.x;
			}
			else if ( !SpecularTexture )
			{
				specular = 0;
			}
			if ( Type == TYPE_CHR_SKIN || Type == TYPE_ENM_EMISSION || Type == TYPE_RING ) reflectance = 0.3;
		}

		if ( Type == TYPE_WATER )
			normalTs = normalize( ( normalTs + DecodeNormalMap( i.Sample( Normal2, uv2 ) ) ) * 0.5 );

		// The input's normal is already turned to the viewer on a back face; the tangent frame is the mesh's own.
		float3 meshNormal = i.FrontFace ? i.Normal : -i.Normal;
		float3 normalWs = TransformNormal( normalTs, meshNormal, i.TangentU, i.TangentV );
		// Two-sided cards light their back faces from the side the camera sees.
		if ( !i.FrontFace ) normalWs = -normalWs;
		float cosTheta = saturate( dot( normalWs, eye ) );
		float3 emission = 0;

		if ( Type == TYPE_CHR_EYE && HasHead > 0 )
		{
			// The eye's painted catch light: a point fixed to the head, specular on the iris normal (xy of the normal map).
			float3 offset = EyeHighLightPosition.zxy * 39.37; // Hedgehog (x, y, z) metres -> s&box (z, x, y) inches
			float3 highlightWs = HeadPosition + HeadAxisX * offset.x + HeadAxisY * offset.y + HeadAxisZ * offset.z;
			float3 toSurface = normalize( i.Position - highlightWs );
			float3 halfway = normalize( eye + toSurface );
			float3 irisNormal = TransformNormal( DecodeNormalMap( float4( normalMap.xy, 0, 1 ) ), meshNormal, i.TangentU, i.TangentV );
			float highlight = pow( saturate( dot( irisNormal, halfway ) ), clamp( PowerGlossLevel.y * 500 * glossMap.x, 1, 1024 ) );
			highlight *= specularLevel * glossMap.x * Fresnel( 0.3, saturate( dot( meshNormal, eye ) ) );
			emission += highlight * EyeHighLightColor.rgb;
		}

		if ( Type == TYPE_ENM_EMISSION || Type == TYPE_LUMINESCENCE )
		{
			// Self-lit: the glow mask (displacement unit), or the whole diffuse when there's none.
			emission += ( HasEmissionMap > 0 ? displacement : diffuse.rgb ) * vertexColor.rgb;
		}

		if ( Type == TYPE_CHR_SKIN )
		{
			// Skin falloff: a view-dependent rim (power z, scale y, base x) tinted by the falloff map, lit by the rim light.
			float falloff = pow( 1 - cosTheta, FalloffParam.z ) * FalloffParam.y + FalloffParam.x;
			emission += falloff * displacement * vertexColor.rgb * RimLight;
		}

		if ( Baked != 0 )
		{
			// Baked terrain lighting: sqrt( indirect irradiance ) in RGB, the sun's baked shadow in alpha.
			float4 gi = i.Sample( GI, i.Uv2, GISampler );
			emission += albedo * gi.rgb * gi.rgb * gi.rgb;
			p.SunShadow = gi.a;
		}

		p.Albedo = albedo;
		p.Alpha = alpha;
		p.Normal = normalWs;
		p.Emission = emission;
		p.Specular = specular * specularTint;
		p.SpecularGloss = specularGloss;
		p.SpecularLevel = specularLevel;
		p.Reflectance = reflectance;
		return p;
	}

	void Output( SurfaceInput<Varyings> i, HedgehogPixel p, inout SurfaceOutput o )
	{
		// Screen-door fade: opaque materials can't blend, so pixels drop out in a fine dither as it falls.
		if ( Fade < 1 && Fade < frac( 52.9829189 * frac( dot( i.ScreenPosition.xy, float2( 0.06711056, 0.00583715 ) ) ) ) )
			o.Coverage = 0;

		// The engine tests an opaque material's alpha against the cutoff, in the depth passes as in the colour pass. A
		// blended one keeps its alpha, so it's cut here. Sky layers are never cut, nor is a material without the alpha
		// test, whatever cutoff its file carries.
		bool tested = AlphaTest != 0 && Type != TYPE_SKY;
		bool blended = Translucent || AdditiveBlend;
		if ( tested && blended && p.Alpha < AlphaTestReference ) o.Coverage = 0;
		o.Opacity = tested || blended ? saturate( p.Alpha ) : 1;
		o.AlphaTestReference = tested ? AlphaTestReference : 0.5;

		o.Albedo = p.Albedo;
		o.Normal = p.Normal;
		o.Emission = p.Emission;

		// s&box has no specular level, so the game's specular strength only sharpens the highlight;
		// a custom Blinn-Phong pass would match intensities exactly.
		float strength = saturate( dot( p.Specular, 1.0 / 3.0 ) * p.SpecularLevel );
		o.Roughness = lerp( 1, 1 - pow( max( p.SpecularGloss, 1 ), 0.2 ) * 0.25, strength );
		if ( Type == TYPE_METAL ) o.Metalness = 1;
		if ( Type == TYPE_RING )
		{
			o.Metalness = 1;
			o.Roughness = 0.1;
		}
		if ( Type == TYPE_WATER ) o.Roughness = 0.05;
	}

	// The depth and shadow passes: opacity for the alpha test, and the fade.
	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		Output( i, Read( i ), o );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		HedgehogPixel p = Read( i );
		Output( i, p, o );

		// Sky layers are unlit, never fogged or shaded.
		if ( Type == TYPE_SKY ) return float4( p.Albedo, p.Alpha );

		if ( Baked != 0 )
		{
			// Stage lights are all baked, so the engine never applies the sun to terrain; shade it here like the game:
			// Lambert plus Blinn-Phong, shadowed by the bake and by the realtime map, which only holds dynamic casters.
			Light sun = {};
			sun.Init( i.Position, BakedIndexedLightConstantByIndex( SUN_BAKE_INDEX ), i.ScreenPosition, i.Normal );
			float nDotL = saturate( dot( p.Normal, sun.Direction ) );
			float3 h = normalize( sun.Direction + i.View );
			float3 highlight = 0;
			if ( nDotL > 0 )
				highlight = p.Specular * p.SpecularLevel * Fresnel( p.Reflectance, saturate( dot( h, i.View ) ) )
					* pow( saturate( dot( p.Normal, h ) ), max( p.SpecularGloss, 1 ) );
			float3 direct = sun.Color * p.SunShadow * sun.Visibility * ( p.Albedo * nDotL + highlight );

			// The bake holds the ambient light, so only the screen-space occlusion darkens it; then distance fog.
			float3 ambient = p.Emission * ScreenSpaceAmbientOcclusion::Sample( i.ScreenPosition );
			return float4( lighting.Fog( ambient + direct ), p.Alpha );
		}

		// Everything else is lit by the scene: decals, the lights and probes, then fog.
		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		float3 color = light.Color( o );
		if ( lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, saturate( p.Alpha ) );
	}
}

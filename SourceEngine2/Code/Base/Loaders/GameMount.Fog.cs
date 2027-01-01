using Sandbox;
using Sandbox.Rendering;
using Sandbox.Volumes;
using System;
using System.Collections.Generic;

namespace SourceEngine2.Base;

abstract partial class GameMount
{
	/// <summary>Cubemap fog thins out above its start height, instead of getting thicker.</summary>
	protected virtual bool CubemapFogFadesWithHeight => false;

	internal readonly record struct VolumetricFogSettings( float Strength, float LightStrength, Color? Tint, BBox? Bounds );

	static VolumetricFogSettings CreateVolumetricFogController( GameObject world, IReadOnlyList<MapLoader.ObjectEntry> entities )
	{
		MapLoader.ObjectEntry? controller = null;
		foreach ( var entity in entities )
		{
			if ( entity.TypeName != "env_volumetric_fog_controller" || entity.GetValue<bool>( "startdisabled" ) ) continue;
			controller ??= entity;
			if ( !entity.GetValue<bool>( "ismaster" ) ) continue;
			controller = entity;
			break;
		}
		if ( controller is not { } fog ) return new( 1, 1, null, null );

		if ( fog.GetResource<Texture>( "fogirradiancevolume" ) is { IsError: false } texture )
			Create( world, fog ).AddComponent<VolumetricFogController>().BakedFogTexture = texture;

		// Component-authored volumes don't inherit the map controller's multiplier.
		var indirect = fog.GetValue( "indirectenabled", true ) ? fog.GetValue( "indirectstrength", 1f ) : 1f;
		var strength = fog.GetValue( "fogstrength", 1f );
		if ( fog.GetString( "tintcolor" ) is null ) return new( strength * indirect, 1, null, null );

		// Controllers with a tint scale the baked light separately from the density.
		var bounds = new BBox( fog.Position + fog.GetValue<Vector3>( "box_mins" ), fog.Position + fog.GetValue<Vector3>( "box_maxs" ) );
		return new( strength, indirect, fog.GetValue( "tintcolor", Color.White ), bounds );
	}

	static void CreateFogVolume( GameObject world, MapLoader.ObjectEntry entity, VolumetricFogSettings fog )
	{
		var strength = entity.GetValue( "fogstrength", 1f ) * fog.Strength;
		if ( strength <= 0 ) return;
		var volume = Create( world, entity ).AddComponent<VolumetricFogVolume>();
		volume.Bounds = new BBox( entity.GetValue( "box_mins", new Vector3( -64 ) ), entity.GetValue( "box_maxs", new Vector3( 64 ) ) );
		volume.Strength = strength;
		volume.FalloffExponent = entity.GetValue( "falloffexponent", 1f );
		if ( fog.Tint is not { } tint )
		{
			volume.Color = entity.GetValue( "fogcolor", Color.White );
			return;
		}

		if ( entity.GetValue<bool>( "overridetintcolor" ) ) tint = entity.GetValue( "tintcolor", tint );
		var light = entity.GetValue<bool>( "overridefogindirectstrength" ) ? entity.GetValue( "fogindirectstrength", 1f ) : fog.LightStrength;
		volume.Color = (tint * light).WithAlpha( 1 );

		// The component only has box falloff. A box with the volume of the sphere comes closest. The baked light
		// maps to the bounds of all volumes, so one that reaches the edge of the map keeps its size.
		if ( entity.GetValue<int>( "shape" ) != 1 || fog.Bounds is not { } map ) return;
		var worldBounds = volume.Bounds.Transform( entity.Transform );
		if ( !map.Grow( -1 ).Contains( worldBounds ) ) return;
		var extents = volume.Bounds.Extents * 0.806f;
		volume.Bounds = new BBox( volume.Bounds.Center - extents, volume.Bounds.Center + extents );
	}

	static Color SkyTint( MapLoader.ObjectEntry sky )
		=> (sky.GetValue( "tint_color", Color.White ) * sky.GetValue( "brightnessscale", 1f )).WithAlpha( 1 );

	// These layers can coexist. The original gradient fades with both horizontal distance
	// and height, while Fog's independent height layer also affects nearby objects.
#pragma warning disable CS0618
	static bool CreateGradientFog( GameObject world, MapLoader.ObjectEntry entity )
	{
		var start = entity.GetValue<float>( "fogstart" );
		var end = entity.GetValue<float>( "fogend" );
		var opacity = entity.GetValue( "fogmaxopacity", entity.GetValue( "fogmaxdensity", 1f ) );
		if ( end <= start || opacity <= 0 || !entity.GetValue( "fogenabled", true ) ) return false;

		var go = Create( world, entity );
		var fog = go.AddComponent<GradientFog>();
		fog.Color = (entity.GetValue<Color>( "fogcolor" ) * entity.GetValue( "fogstrength", 1f )).WithAlpha( opacity );
		fog.StartDistance = start;
		fog.EndDistance = end;
		fog.FalloffExponent = entity.GetValue( "fogfalloffexponent", entity.GetValue( "fogexponent", 1f ) );
		if ( entity.GetValue( "heightfog", entity.TypeName == "env_gradient_fog" ) )
		{
			fog.Height = entity.GetValue<float>( "fogendheight" );
			if ( entity.GetString( "fogstartheight" ) is not null )
			{
				var bottom = entity.GetValue<float>( "fogstartheight" );
				go.LocalPosition = entity.Position.WithZ( bottom );
				fog.Height -= bottom;
			}
			fog.VerticalFalloffExponent = entity.GetValue( "fogverticalexponent", 1f );
		}
		else
		{
			// The distance gradient extends through the entire vertical range.
			fog.Height = float.MaxValue;
		}
		return true;
	}

	void CreateCubemapFog( GameObject world, MapLoader.ObjectEntry entity, IReadOnlyList<MapLoader.ObjectEntry> entities,
		SkyBox2D sky, string skyboxMaterial, bool hasGradient )
	{
		var start = entity.GetValue<float>( "cubemapfogstartdistance" );
		var end = entity.GetValue<float>( "cubemapfogenddistance" );
		var opacity = entity.GetValue( "cubemapfogmaxopacity", 1f );
		if ( end <= start || opacity <= 0 ) return;

		var rotation = entity.Rotation;
		var tint = Color.White;
		var source = entity.GetValue<int>( "cubemapfogsource" );
		var material = source switch
		{
			1 => null,
			2 => entity.GetResource<Material>( "cubemapfogskymaterial" ),
			_ => entity.GetResource<Material>( "cubemapfogmaterial" )
		};
		if ( source == 1 && entity.GetString( "cubemapfogskyentity" ) is { Length: > 0 } target )
		{
			foreach ( var candidate in entities )
			{
				if ( candidate.TypeName != "env_sky" || candidate.TargetName != target ) continue;
				material = candidate.GetResource<Material>( "skyname" );
				rotation = candidate.Rotation;
				tint = SkyTint( candidate );
				break;
			}
		}
		if ( material is null && sky is not null )
		{
			material = sky.SkyMaterial;
			rotation = sky.LocalRotation;
			tint = sky.Tint;
		}
		if ( material is null && skyboxMaterial is not null ) material = Material.Load( skyboxMaterial );
		if ( material?.GetTexture( "g_tSkyTexture" ) is not { IsError: false } ) return;
		tint *= MathF.Pow( 2, material.GetVector4( "g_flBrightnessExposureBias" ).x );

		var go = Create( world, entity );
		go.LocalRotation = rotation;
		var exponent = entity.GetValue( "cubemapfogfalloffexponent", 1f );
		var blur = 1 - entity.GetValue( "cubemapfoglodbiase", 0.5f );

		// The components can't fade the distance fog with height. It stays full above the start height,
		// where it has the color of the sky behind it.
		var heightWidth = CubemapFogFadesWithHeight ? 0 : entity.GetValue<float>( "cubemapfogheightwidth" );
		if ( hasGradient || heightWidth > 0 )
		{
			// The legacy pair composites the gradient first, then the directional layer.
			var layer = go.AddComponent<CubemapFog>();
			layer.Sky = material;
			layer.Tint = tint;
			layer.StartDistance = start;
			layer.EndDistance = end;
			layer.FalloffExponent = exponent;
			layer.Blur = blur;
			layer.HeightStart = entity.GetValue<float>( "cubemapfogheightstart" );
			layer.HeightWidth = heightWidth;
			layer.HeightExponent = entity.GetValue( "cubemapfogheightexponent", 1f );
			return;
		}

		// Source scales the entire distance curve by opacity. MaximumOpacity would clip it.
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
		volume.BlendWeight = Math.Clamp( opacity, 0, 1 );
		var fog = go.AddComponent<Fog>();
		fog.Mode = FogMode.Distance;
		fog.DistanceRange = new Vector2( start, end );
		fog.FalloffExponent = exponent;
		fog.ColorSource = FogColorSource.CustomSky;
		fog.Sky = material;
		fog.Color = tint;
		fog.SkyBlurDistanceRange = fog.DistanceRange;
		fog.SkyBlurFar = blur;
		fog.SunLightingEnabled = false;
		fog.SkyAffect = 0;
	}
#pragma warning restore CS0618
}

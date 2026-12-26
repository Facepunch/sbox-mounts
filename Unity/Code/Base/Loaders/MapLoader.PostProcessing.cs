namespace Unity;

/// <summary>Post processing and fog, as a game's mount says its maps have them, since they aren't read from the scene.</summary>
partial class MapLoader
{
	/// <summary>The bloom, occlusion, grading, tonemapping and vignette the game's mount gives a map.</summary>
	void AddPostProcessing()
	{
		GameObject post = null;
		GameObject Post()
		{
			if ( post is not null ) return post;
			post = new GameObject( true, "Post processing" );
			post.AddComponent<PostProcessVolume>().SceneVolume = new() { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
			return post;
		}

		if ( Host.Bloom( title ) is { } bloom )
		{
			var effect = Post().AddComponent<Bloom>();
			effect.Scatter = bloom.Scatter;
			effect.SoftKnee = bloom.SoftKnee;
			if ( bloom.Threshold > 0 )
			{
				// A high definition camera keeps what's under the threshold and mixes in the blur of what's over it. Ours adds
				// the blur and keeps all of the image, which brightens only the little that's over it.
				effect.Mode = SceneCamera.BloomAccessor.BloomMode.Additive;
				effect.Strength = bloom.Strength;
				effect.Threshold = bloom.Threshold;
			}
			else
			{
				// With no threshold, blurring the whole image in mixes it as a high definition camera does.
				effect.Mode = SceneCamera.BloomAccessor.BloomMode.Blur;
				effect.Strength = bloom.Strength;
				effect.Threshold = 0;
			}
		}

		if ( Host.AmbientOcclusion is { } occlusion )
		{
			var effect = Post().AddComponent<AmbientOcclusion>();
			effect.Intensity = occlusion.Intensity;
			effect.Radius = (int)MathF.Round( occlusion.Radius * Space.Scale );
		}

		// Unity vignettes and grades the exposed colour, then tonemaps it, at the exposure the lights were scaled for rather
		// than one the camera adapts to. Ours does all three after bloom, where s&box tonemaps.
		var tonemap = Host.Tonemapping( title );
		var lookup = Host.GradingLookup( title );
		var vignette = Host.Vignette( title );
		if ( tonemap != Tonemap.None || lookup is not null || vignette is not null )
		{
			var effect = Post().AddComponent<Tonemapping>();
			effect.AutoExposureEnabled = false;
			effect.MinimumExposure = effect.MaximumExposure = 1;
			effect.ExposureCompensation = 0;
			var curve = effect.AddComponent<UnityTonemap>();
			curve.Mode = tonemap;
			curve.Grading = lookup;
			if ( vignette is { } v )
			{
				curve.Vignette = new Vector4( v.Intensity, v.Smoothness, v.Roundness, v.Rounded ? 1 : 0 );
				curve.VignetteCenter = v.Center;
				curve.VignetteColor = v.Color;
			}
		}
	}

	// A volumetric fog volume of strength 1 hides all but 1/e of what's behind it in about 10 m, measured by how it dims a sky.
	const float VolumetricMetres = 10;

	/// <summary>The exponential fog the game's mount gives a map, if any, over a black sky. Returns whether there was one.</summary>
	bool AddFog( GameObject sky )
	{
		if ( Host.Fog( title ) is not { } exponential ) return false;
		var layer = new GameObject( true, "Fog" ).AddComponent<Sandbox.Fog>();
		layer.Mode = Sandbox.Rendering.FogMode.Exponential;
		layer.ColorSource = FogColorSource.Constant;
		layer.Color = exponential.Color;
		layer.AttenuationDistance = exponential.MeanFreePath * Space.Scale;
		layer.MaxDistance = exponential.SkyDistance * Space.Scale;
		layer.SkyAffect = 1;
		layer.SunLightingEnabled = false;
		if ( exponential.VolumetricDistance > 0 )
		{
			// Out to its distance, the fog is volumetric, so lights scatter in it, and it's plain fog beyond.
			layer.StartDistance = exponential.VolumetricDistance * Space.Scale;
			var volume = layer.GameObject.AddComponent<VolumetricFogVolume>();
			volume.Bounds = BBox.FromPositionAndSize( Vector3.Zero, 1000000 );
			volume.Strength = VolumetricMetres / exponential.MeanFreePath;
			volume.Color = Color.White;
			var scattering = layer.GameObject.AddComponent<VolumetricFogSettings>();
			scattering.Anisotropy = exponential.Anisotropy;
			scattering.DrawDistance = exponential.VolumetricDistance * Space.Scale;
		}
		// The fog is all there is of the sky, so it covers a black one. A camera's clear colour isn't fogged, so there has to be one.
		var black = sky.Components.Get<SkyBox2D>() ?? sky.AddComponent<SkyBox2D>();
		black.SkyMaterial ??= Material.Load( "materials/skybox/skybox_dark_01.vmat" );
		black.Tint = Color.Black;
		black.SkyIndirectLighting = false;
		return true;
	}
}

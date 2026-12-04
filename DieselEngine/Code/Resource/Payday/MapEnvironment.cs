namespace Diesel;

static class MapEnvironment
{
	/// <summary>
	/// Fog range in centimetres. The 2.5 km scale is visually calibrated, not confirmed source data.
	/// </summary>
	const float FogRange = 250000;

	public static void Add( GameObject root, EnvironmentSettings environment )
	{
		AddFog( root, environment?.Fog );
		// Light forward points away from d_sun; use the fallback if unavailable or below the horizon.
		var towardsSun = environment?.SunDirection;
		bool authored = towardsSun is { } d && d.z > 0.01f;
		var sun = new GameObject( true, authored ? "Sunlight" : "Sunlight (preview direction)" )
		{
			Parent = root,
			WorldRotation = authored ? Rotation.LookAt( -towardsSun.Value ) : Rotation.From( 55, 30, 0 ),
		};
		var color = environment?.Sun ?? new Vector3( 0.7f, 0.7f, 0.7f );
		sun.AddComponent<DirectionalLight>().LightColor = new Color( color.x, color.y, color.z );
		// Scene-wide shader lighting covers spawned models too; extra ambient would double-light them.
		if ( environment?.HasSky == true )
		{
			var lighting = root.AddComponent<PaydayEnvironmentLighting>();
			lighting.SkyTop = environment.SkyTop.Value;
			lighting.SkyBottom = environment.SkyBottom.Value;
		}
		else
			new GameObject( true, "Preview ambient (missing environment)" ) { Parent = root }
				.AddComponent<AmbientLight>().Color = Color.White * 0.3f;
	}

	static void AddFog( GameObject root, EnvironmentSettings.FogSettings settings )
	{
		if ( settings is null ) return;
		var go = new GameObject( true, "Fog" ) { Parent = root };
		go.AddComponent<PostProcessVolume>().SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		var fog = go.AddComponent<Fog>();
		fog.Mode = Sandbox.Rendering.FogMode.Distance;
		fog.DistanceRange = new Vector2( settings.Start, settings.End ) * FogRange * Coordinates.Scale;
		fog.FalloffExponent = 1;
		fog.MaximumOpacity = settings.FarOpacity;
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = new Color( settings.Color.x, settings.Color.y, settings.Color.z );
		fog.HeightEnabled = false;
		fog.SunLightingEnabled = false;
		// Diesel draws the sky underlay separately from the world's fog; keep the sky clear.
		fog.SkyAffect = 0;
	}
}

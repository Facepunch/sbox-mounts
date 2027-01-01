using System;

namespace Source1.Vtmb;

/// <summary>
/// A world light the model light probes index (<c>Map.ModelLightProbes.cs</c>), with the Source attenuation
/// <see cref="SourceModelShadows"/> scores it by.
/// </summary>
[Hide]
public sealed class SourceIndexedLight : Component
{
	/// <summary>The light's <c>dworldlight_t</c> intensity: radiance is this over the attenuation.</summary>
	[Property] public Vector3 Intensity { get; set; }
	[Property] public float Constant { get; set; }
	[Property] public float Linear { get; set; }
	[Property] public float Quadratic { get; set; }
	[Property] public float Reach { get; set; }

	internal Light Light => _light.IsValid() ? _light : _light = GetComponent<Light>();
	private Light _light;

	/// <summary>Radiance at <paramref name="position"/> by luminance, ignoring the spot cone and occlusion.</summary>
	internal float BrightnessAt( Vector3 position )
	{
		float distance = WorldPosition.Distance( position );
		if ( distance > Reach )
			return 0;
		float attenuation = Constant + Linear * distance + Quadratic * distance * distance;
		return attenuation > 0 ? Vector3.Dot( Intensity, new Vector3( 0.299f, 0.587f, 0.114f ) ) / attenuation : 0;
	}
}

/// <summary>
/// Gives the few brightest indexed lights around the camera realtime shadows, the cheap way Hammer's stationary lights
/// do it: a baked light's shadow map (<see cref="Light.MixedShadows"/>) draws only dynamic casters, since its static
/// shadows are already in the lightmap. Models get these shadows through the probes' indexed lights; the baked world
/// doesn't receive them (the game's <c>CharacterShadows</c> decals ground the characters instead). Bloodlines itself cast a render-to-texture shadow away from each strong nearby light (<c>C_BaseEntity::UpdateShadows</c>).
/// </summary>
[Hide]
public sealed class SourceModelShadows : Component
{
	/// <summary>How many lights cast shadows at once, at most 4. 0 turns them off.</summary>
	public static int MaxLights { get; set; } = 2;

	private const float Interval = 0.2f;

	private readonly HashSet<SourceIndexedLight> _shadowed = [];
	private float _nextUpdate;

	protected override void OnUpdate()
	{
		if ( RealTime.Now < _nextUpdate )
			return;
		_nextUpdate = RealTime.Now + Interval;
		var camera = Scene.Camera;
		var count = Math.Clamp( MaxLights, 0, 4 );
		var chosen = camera is null || count == 0 ? [] : GetComponentsInChildren<SourceIndexedLight>()
			.Select( light => (Light: light, Brightness: light.BrightnessAt( camera.WorldPosition )) )
			.Where( x => x.Brightness > 0 && x.Light.Light is not DirectionalLight )
			.OrderByDescending( x => x.Brightness ).Take( count ).Select( x => x.Light ).ToArray();

		foreach ( var light in _shadowed.Except( chosen ).ToArray() )
		{
			if ( light.Light.IsValid() )
				light.Light.Shadows = false;
			_shadowed.Remove( light );
		}

		foreach ( var chose in chosen )
		{
			if ( _shadowed.Add( chose ) )
			{
				chose.Light.MixedShadows = true;
				chose.Light.Shadows = true;
			}
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var light in _shadowed )
			if ( light.Light.IsValid() )
				light.Light.Shadows = false;
		_shadowed.Clear();
	}
}

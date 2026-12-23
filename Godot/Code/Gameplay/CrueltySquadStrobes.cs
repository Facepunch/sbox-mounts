using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// The club's strobe lights in Neuron Activator (Bonus4, Levels/strobe.gd). Every physics tick (30 a second), a lamp
/// within 30 m of the player is a negative white light of energy 5, taking the light off all it reaches, but for every
/// sixth tick, when it flashes green at energy 3 + 3 sin(t / 100). Further away it's hidden, and the club is lit as the
/// rest of the level.
///
/// The flash is a real light, as Apartment Atrocity's police lights are, so it lands on everything. s&box has no negative
/// lights: the mount's shaders take the light away themselves (CsqStrobe0 and 1), and other models, s&box's own weapons,
/// characters and props, are tinted dark until the next flash.
/// </summary>
public sealed partial class CrueltySquadStrobes : Component
{
	const float Tick = 1f / 30;
	const float Reach = 30 * SboxSpace.InchesPerMetre;
	const float Taken = 5;

	/// <summary>What's left of a model's colour in the thick of it: only the sides facing a lamp go black in the game.</summary>
	const float Darkest = 0.08f;

	/// <summary>How many the shaders take: the level has two.</summary>
	public const int Most = 2;

	/// <summary>The lamps, each where its flash is.</summary>
	[Property] public List<PointLight> Lamps { get; set; } = [];

	static readonly string[] Places = ["CsqStrobe0", "CsqStrobe1"];
	static readonly string[] Lights = ["CsqStrobeLight0", "CsqStrobeLight1"];

	readonly ExposureHold _exposure = new();
	readonly List<ModelRenderer> _dimmed = [];
	readonly bool[] _on = new bool[Most];
	(int Lamps, bool Flash) _shown = (0, true);
	float _time;
	int _tick;

	/// <summary>A lamp's green light. Its fade is fitted to Godot's 1 - d / range: whole to a third of the way, half at half way, none at the end.</summary>
	public void Add( GameObject go, float range )
	{
		var light = go.AddComponent<PointLight>();
		light.Radius = range;
		light.Attenuation = 60000f / (range * range); // s&box: 10000 / attenuation × (1 / d² - 1 / range²)
		light.LightColor = Color.Black;
		light.Shadows = false;
		Lamps.Add( light );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;

		_time += MathF.Min( Time.Delta, 1 );
		while ( _time >= Tick )
		{
			_time -= Tick;
			_tick++;
		}

		var flash = _tick % 6 == 0;
		var green = new Color( 0, 3 + MathF.Sin( _tick * 0.01f ) * 3, 0 );

		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		var eye = player.IsValid() ? player.WorldPosition : Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : WorldPosition;
		var hold = 0f;
		var lit = 0;

		for ( var i = 0; i < Most; i++ )
		{
			var lamp = i < Lamps.Count ? Lamps[i] : null;
			var distance = lamp.IsValid() ? lamp.WorldPosition.Distance( eye ) : float.MaxValue;
			var on = _on[i] = distance <= Reach;

			if ( lamp.IsValid() )
				lamp.LightColor = on && flash ? green : Color.Black;

			var place = on ? lamp.WorldPosition : Vector3.Zero;
			Scene.RenderAttributes.Set( Places[i], new Vector4( place.x, place.y, place.z, on ? lamp.Radius : 0 ) );
			Scene.RenderAttributes.Set( Lights[i], on && !flash ? new Vector3( -Taken, -Taken, -Taken ) : Vector3.Zero );

			// Wholly held in the lamp's range, let go by where it goes out.
			if ( on )
			{
				lit |= 1 << i;
				hold = MathF.Max( hold, Math.Clamp( (Reach - distance) / MathF.Max( Reach - lamp.Radius, 1 ), 0, 1 ) );
			}
		}

		if ( _shown != (lit, flash) )
		{
			_shown = (lit, flash);
			Undim();
			if ( lit != 0 && !flash )
				Dim();
		}

		_exposure.Hold( Scene, hold );
	}

	/// <summary>Darkens the models near the lamps that aren't the mount's own. Only as they're drawn: their Tint isn't touched.</summary>
	void Dim()
	{
		foreach ( var renderer in Scene.GetAllComponents<ModelRenderer>() )
		{
			if ( !renderer.SceneObject.IsValid() || renderer.Model?.Name?.Contains( "crueltysquad", StringComparison.OrdinalIgnoreCase ) == true )
				continue;

			var at = renderer.SceneObject.Bounds.Center;
			var taken = 0f;
			for ( var i = 0; i < Most; i++ )
				if ( _on[i] )
					taken += MathF.Max( 1 - Lamps[i].WorldPosition.Distance( at ) / Lamps[i].Radius, 0 ) * Taken;
			if ( taken <= 0.01f )
				continue;

			var left = MathF.Max( 1 - taken, Darkest );
			var tint = renderer.Tint;
			renderer.SceneObject.ColorTint = new Color( tint.r * left, tint.g * left, tint.b * left, tint.a );
			_dimmed.Add( renderer );
		}
	}

	void Undim()
	{
		foreach ( var renderer in _dimmed )
			if ( renderer.IsValid() && renderer.SceneObject.IsValid() )
				renderer.SceneObject.ColorTint = renderer.Tint;
		_dimmed.Clear();
	}

	protected override void OnDisabled()
	{
		Undim();
		_shown = (0, true);
		_exposure.Restore();
		for ( var i = 0; i < Most; i++ )
			Scene.RenderAttributes.Set( Places[i], Vector4.Zero );
	}
}

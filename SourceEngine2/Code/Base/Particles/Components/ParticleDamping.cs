using Sandbox;
using System;

namespace SourceEngine2.Base;

/// <summary>Reduce each step's displacement near an anchor, then release it over time.</summary>
[Hide]
sealed class ParticleDamping : ParticleController
{
	[Property] public GameObject Center { get; set; }
	[Property] public float Range { get; set; }
	[Property] public float Exponent { get; set; }
	[Property] public float Strength { get; set; }
	[Property] public Vector2 FadeOut { get; set; }

	float elapsed;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		elapsed = 0;
	}

	protected override void OnAfterStep( float delta )
	{
		elapsed += delta;
		if ( !Center.IsValid() || Range <= 0 || delta <= 0 ) return;
		var strength = Strength;
		if ( FadeOut.y > 0 )
		{
			if ( elapsed >= FadeOut.y ) return;
			if ( elapsed > FadeOut.x ) strength *= (FadeOut.y - elapsed) / (FadeOut.y - FadeOut.x);
		}

		var center = Center.WorldPosition;
		foreach ( var p in ParticleEffect.Particles )
		{
			var distance = p.Position.Distance( center );
			if ( distance >= Range ) continue;
			var loss = strength * (1 - MathF.Pow( distance / Range, Exponent ));
			p.Position -= p.Velocity * (delta * loss);
			p.Velocity *= 1 - loss;
		}
	}
}

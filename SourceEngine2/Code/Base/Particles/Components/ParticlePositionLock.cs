using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticlePositionLock : ParticleController
{
	[Property] public GameObject Target { get; set; }
	[Property] public float Range { get; set; }
	[Property] public float Strength { get; set; }

	Vector3? previous;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		previous = null;
	}

	protected override void OnBeforeStep( float delta )
	{
		if ( !Target.IsValid() ) return;
		var current = Target.WorldPosition;
		var move = (current - (previous ?? current)) * Strength;
		previous = current;
		if ( move.IsNearlyZero() ) return;

		foreach ( var p in ParticleEffect.Particles )
		{
			if ( Range <= 0 )
			{
				p.Position += move;
				continue;
			}

			// Source biases the smooth distance falloff toward the control point.
			var t = Math.Clamp( (p.Position + move).Distance( current ) / Range, 0, 1 );
			var weight = 1 - t * t * (3 - 2 * t);
			p.Position += move * (weight / (4 - 3 * weight));
		}
	}
}

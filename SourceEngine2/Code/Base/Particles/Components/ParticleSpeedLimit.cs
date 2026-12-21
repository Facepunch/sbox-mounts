using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleSpeedLimit : ParticleController
{
	[Property] public ParticleFloat Minimum { get; set; }
	[Property] public ParticleFloat Maximum { get; set; }

	protected override void OnParticleStep( Particle p, float life )
	{
		var min = Minimum.Evaluate( p, 1 );
		var max = Maximum.Evaluate( p, 2 );
		var speed = p.Velocity.Length;
		if ( speed > 0 ) p.Velocity *= Math.Clamp( speed, min, Math.Max( min, max ) ) / speed;
	}
}

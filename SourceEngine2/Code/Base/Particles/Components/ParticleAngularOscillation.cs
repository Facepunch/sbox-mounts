using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleAngularOscillation : ParticleController
{
	[Property] public ParticleFloat Rate { get; set; }
	[Property] public ParticleFloat Frequency { get; set; }
	[Property] public bool RelativeTime { get; set; }
	[Property] public Angles Axis { get; set; }

	float step;
	protected override void OnBeforeStep( float delta ) => step = delta;

	protected override void OnParticleStep( Particle p, float life )
	{
		var time = RelativeTime ? life : p.Age;
		var phase = time * Frequency.Evaluate( p, 1 ) * MathF.Tau;
		p.StartAngles += Axis * (MathF.Sin( phase ) * Rate.Evaluate( p, 2 ) * step);
	}
}

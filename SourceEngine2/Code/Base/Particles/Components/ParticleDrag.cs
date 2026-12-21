using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleDrag : ParticleController
{
	[Property, Range( 0, 1 )] public float Drag { get; set; }

	float retention;

	// Fraction of velocity lost per 1/30 second, independent of the simulation step.
	protected override void OnBeforeStep( float delta ) => retention = MathF.Pow( 1 - Math.Clamp( Drag, 0, 1 ), 30 * delta );
	protected override void OnParticleStep( Particle p, float life ) => p.Velocity *= retention;
}

using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleLocalVelocity : ParticleController
{
	[Property] public ParticleVector3 Velocity { get; set; }

	protected override void OnParticleCreated( Particle p ) => p.Velocity += WorldRotation * Velocity.Evaluate( p, 1 );
}

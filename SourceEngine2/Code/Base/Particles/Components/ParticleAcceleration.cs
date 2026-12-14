using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleAcceleration : ParticleController
{
	[Property] public ParticleVector3 Acceleration { get; set; }
	[Property] public bool Local { get; set; }

	float step;
	Rotation rotation;

	protected override void OnBeforeStep( float delta )
	{
		step = delta;
		rotation = WorldRotation;
	}

	protected override void OnParticleStep( Particle p, float life )
	{
		var force = Acceleration.Evaluate( p, 1 );
		p.Velocity += (Local ? rotation * force : force) * step;
	}
}

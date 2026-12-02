namespace Source1;

/// <summary>Samples independent world-space acceleration on each simulation step.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleRandomForce : ParticleController
{
	[Property] public ParticleVector3 Acceleration { get; set; }
	float _step;

	protected override void OnBeforeStep( float delta ) => _step = delta;

	protected override void OnParticleStep( Particle particle, float delta )
	{
		var random = System.Random.Shared;
		particle.Velocity += Acceleration.Evaluate( delta, random.Float(), random.Float(), random.Float() ) * (_step * particle.TimeScale);
	}
}

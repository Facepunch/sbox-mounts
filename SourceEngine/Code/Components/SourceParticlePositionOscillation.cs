namespace Source1;

[Category( "Source 1" )]
public sealed class SourceParticlePositionOscillation : ParticleController
{
	[Property] public ParticleVector3 Rate { get; set; }
	[Property] public ParticleVector3 Frequency { get; set; }
	[Property] public ParticleFloat Start { get; set; }
	[Property] public ParticleFloat End { get; set; }
	[Property] public float Multiplier { get; set; }
	[Property] public float Phase { get; set; }

	protected override void OnParticleStep( Particle particle, float life )
	{
		if ( life < Start.Evaluate( particle, 11 ) || life >= End.Evaluate( particle, 12 ) ) return;
		var phase = Frequency.Evaluate( particle, 8 ) * (Multiplier * life) + Vector3.One * Phase;
		var wave = new Vector3( SourceParticleMath.OscillationWave( phase.x ), SourceParticleMath.OscillationWave( phase.y ), SourceParticleMath.OscillationWave( phase.z ) );
		// Basic movement carries this step's position offset into the next step's velocity.
		particle.Velocity += Rate.Evaluate( particle, 3 ) * wave;
	}
}

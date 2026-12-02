namespace Source1;

public abstract class SourceParticleInitializer : Component
{
	internal abstract void Initialize( Particle particle );
}

/// <summary>Runs spawn operations in PCF order so each one sees the attributes written before it.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleInitialization : ParticleController
{
	[Property] public SourceParticleInitializer[] Steps { get; set; } = [];

	protected override void OnParticleCreated( Particle particle )
	{
		foreach ( var step in Steps ) step.Initialize( particle );
	}
}

using System;

namespace Source1;

/// <summary>Scales each particle's displacement as it approaches the control point.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleDampen : ParticleController
{
	[Property] public float Range { get; set; } = 100;
	[Property] public float Exponent { get; set; } = 1;

	Vector3 _center;

	protected override void OnBeforeStep( float delta ) => _center = WorldPosition;

	protected override void OnParticleStep( Particle particle, float life )
	{
		var distance = particle.Position.Distance( _center );
		if ( distance < Range && Exponent > 0 )
			particle.Velocity *= MathF.Pow( distance / Range, Exponent );
	}
}

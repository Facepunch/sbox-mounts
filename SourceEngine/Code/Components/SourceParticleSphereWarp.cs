namespace Source1;

/// <summary>Scales a sphere emission and its radial velocity along the control point's axes.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleSphereWarp : ParticleController
{
	[Property] public Vector3 AxisScale { get; set; } = Vector3.One;
	[Property] public ParticleFloat RadialVelocity { get; set; }

	protected override void OnParticleCreated( Particle particle )
	{
		var offset = particle.Position - WorldPosition;
		var rotation = WorldRotation;
		var warped = rotation * ((rotation.Inverse * offset) * AxisScale);
		particle.StartPosition += warped - offset;
		particle.Position += warped - offset;
		var velocity = particle.Velocity + offset.Normal * RadialVelocity.Evaluate( 0, particle.Rand( 4724 ) );
		particle.Velocity = rotation * ((rotation.Inverse * velocity) * AxisScale);
	}
}

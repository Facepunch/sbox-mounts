namespace Source1;

/// <summary>Keeps a particle's radius on the visible side of an authored plane.</summary>
[Category( "Source 1" )]
public sealed class SourceParticlePlaneConstraint : ParticleController
{
	[Property] public Vector3 Point { get; set; }
	[Property] public Vector3 Normal { get; set; } = Vector3.Up;
	[Property] public bool GlobalPoint { get; set; }
	[Property] public bool GlobalNormal { get; set; }
	[Property] public float RadiusScale { get; set; } = 0.5f;

	protected override void OnAfterStep( float delta )
	{
		if ( delta <= 0 ) return;
		var point = GlobalPoint ? Point : WorldPosition + WorldRotation * Point;
		var normal = (GlobalNormal ? Normal : WorldRotation * Normal).Normal;
		foreach ( var particle in ParticleEffect.Particles )
		{
			var penetration = particle.Size.x * RadiusScale - (particle.Position - point).Dot( normal );
			if ( penetration <= 0 ) continue;
			var correction = normal * penetration;
			particle.Position += correction;
			// Source derives next frame's velocity from the constrained position.
			particle.Velocity += correction / delta;
		}
	}
}

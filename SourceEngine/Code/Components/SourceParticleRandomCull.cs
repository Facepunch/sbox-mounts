namespace Source1;

/// <summary>Gives each particle a chance to expire on each simulation step within the authored age range.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleRandomCull : ParticleController
{
	[Property] public Vector2 AgeRange { get; set; } = new( 0, 1 );
	[Property] public float Chance { get; set; } = 0.5f;
	[Property] public float Exponent { get; set; } = 1;

	protected override void OnAfterStep( float delta )
	{
		var particles = ParticleEffect.Particles;
		var random = System.Random.Shared;
		for ( int i = particles.Count - 1; i >= 0; i-- )
		{
			var p = particles[i];
			// LifeDelta was sampled before this step advanced the particle's age.
			var lifetime = p.DeathTime - p.BornTime;
			var age = lifetime > 0 ? (p.Age / lifetime).Clamp( 0, 1 ) : 1;
			if ( age < AgeRange.x || age > AgeRange.y || random.NextSingle() >= Chance ) continue;
			var threshold = AgeRange.x + (AgeRange.y - AgeRange.x) * System.MathF.Pow( random.NextSingle(), Exponent );
			if ( age >= threshold ) ParticleEffect.Terminate( p );
		}
	}
}

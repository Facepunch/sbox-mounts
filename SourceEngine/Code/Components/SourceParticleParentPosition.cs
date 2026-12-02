namespace Source1;

/// <summary>Emits a child particle at a live parent particle, optionally inheriting its velocity.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleParentPosition : SourceParticleInitializer
{
	[Property] public ParticleEffect Source { get; set; }
	[Property] public bool RandomParent { get; set; }
	[Property] public int Increment { get; set; } = 1;
	[Property] public float VelocityScale { get; set; }
	int _next;

	internal override void Initialize( Particle particle )
	{
		if ( !Source.IsValid() )
		{
			particle.StartPosition = particle.Position = Vector3.Zero;
			particle.Velocity = Vector3.Zero;
			return;
		}

		var parents = Source.Particles;
		if ( parents.Count == 0 )
		{
			particle.DeathTime = particle.BornTime;
			return;
		}

		if ( _next < 0 || _next >= parents.Count ) _next = 0;
		var parent = parents[RandomParent ? Game.Random.Int( 0, parents.Count - 1 ) : _next];
		particle.StartPosition = particle.Position = parent.Position;
		particle.Velocity = parent.Velocity * VelocityScale;
		_next += Increment;
	}
}

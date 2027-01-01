using System;

namespace Source1;

/// <summary>Sample lifetime at emission time instead of choosing a random point on the curve.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleEmissionLifetime : ParticleController
{
	[Property] public Vector2 Window { get; set; } = new( 0, 1 );
	[Property] public ParticleFloat Lifetime { get; set; } = 1;
	float _age;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta ) => _age += delta;

	// The simulation resets the particle lifetime at the start of each step. Apply the authored
	// lifetime before the renderer evaluates the size and color curves.
	protected override void OnParticleStep( Particle particle, float life )
	{
		if ( Window.y <= 0 ) return;
		var time = Math.Clamp( (_age - particle.Age - Window.x) / Window.y, 0, 1 );
		var duration = Lifetime.Evaluate( time, particle.Rand( 145 ) );
		particle.DeathTime = particle.BornTime + duration;
		particle.LifeDelta = duration > 0 ? Math.Min( 1, particle.Age / duration ) : 1;
		if ( particle.LifeDelta >= 1 ) particle.Kill();
	}
}

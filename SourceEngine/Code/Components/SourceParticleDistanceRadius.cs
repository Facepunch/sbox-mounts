namespace Source1;

/// <summary>
/// Remap Distance to Control Point to Scalar on radius, as an operator: each step a particle's size follows its distance from
/// the effect origin, optionally as a multiple of its initial radius.
/// </summary>
[Category( "Source 1" )]
public sealed class SourceParticleDistanceRadius : ParticleController
{
	[Property] public Vector2 Distance { get; set; }
	[Property] public Vector2 Output { get; set; }
	[Property] public bool ScaleInitial { get; set; }
	[Property] public bool OnlyInRange { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	float _age, _strength;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta )
	{
		_age += delta;
		_strength = SourceParticleMath.Strength( _age, FadeIn, FadeOut, Period );
	}

	protected override void OnParticleStep( Particle particle, float life )
	{
		if ( _strength <= 0 ) return;
		var distance = particle.Position.Distance( WorldPosition );
		if ( OnlyInRange && (distance < Distance.x || distance > Distance.y) ) return;
		var output = SourceParticleMath.RemapClamped( distance, Distance.x, Distance.y, Output.x, Output.y );
		// Source stores radius; s&box's start scale is the sprite's full width, the authored radius doubled
		var size = ScaleInitial ? particle.StartScale * output : output * 2;
		var current = particle.StartScale * ParticleEffect.Scale.Evaluate( particle, 0 );
		particle.Size = float.Lerp( current, size * ParticleEffect.Scale.Evaluate( particle, 0 ), _strength );
	}
}

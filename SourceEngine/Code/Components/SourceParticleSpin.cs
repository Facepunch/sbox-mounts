namespace Source1;

[Category( "Source 1" )]
public sealed class SourceParticleSpin : ParticleController
{
	[Property] public float Rate { get; set; }
	[Property] public float Minimum { get; set; }
	[Property] public float StopTime { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	float _age, _rate, _delta;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta )
	{
		// The fade follows the effect clock. Each particle slows over its own lifetime.
		_age += delta;
		_delta = delta;
		_rate = Rate * SourceParticleMath.Strength( _age, FadeIn, FadeOut, Period );
	}

	protected override void OnParticleStep( Particle particle, float life )
	{
		var turn = _delta * SourceParticleMath.SpinRate( life, _rate, StopTime, Minimum );
		particle.StartAngles.roll += turn;
		particle.Angles.roll += turn;
	}
}

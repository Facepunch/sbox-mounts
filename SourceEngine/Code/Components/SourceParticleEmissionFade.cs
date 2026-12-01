using Sandbox.Utility;

namespace Source1;

/// <summary>Modulates emission with the authored time fade and noise range.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleEmissionFade : ParticleController
{
	[Property] public ParticleEmitter Emitter { get; set; }
	[Property] public float Rate { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	[Property] public Vector2? NoiseRange { get; set; }
	[Property] public float TimeScale { get; set; }
	[Property] public float WorldTimeScale { get; set; }
	[Property] public float TimeOffset { get; set; }
	[Property] public bool Absolute { get; set; }
	[Property] public bool Invert { get; set; }
	static readonly INoiseField NoiseField = Noise.ValueField( new( Frequency: 1 ) );
	float _age;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta )
	{
		_age += delta;
		float rate = Rate;
		if ( NoiseRange is { } range )
		{
			float time = (_age + TimeOffset) * TimeScale + RealTime.Now * 1000 * WorldTimeScale;
			float value = NoiseField.Sample( time, time, time ) * 2 - 1;
			if ( Absolute ) value = System.MathF.Abs( value );
			if ( Invert ) value = 1 - value;
			if ( !Absolute ) value = (value + 1) * 0.5f;
			rate = System.MathF.Max( 0, range.x + (range.y - range.x) * value );
		}
		Emitter.Rate = rate * SourceParticleMath.Strength( _age, FadeIn, FadeOut, Period );
	}
}

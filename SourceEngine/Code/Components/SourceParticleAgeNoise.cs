using Sandbox.Utility;

namespace Source1;

[Category( "Source 1" )]
public sealed class SourceParticleAgeNoise : ParticleController
{
	[Property] public Vector2 Range { get; set; }
	[Property] public float TimeScale { get; set; }
	[Property] public float TimeOffset { get; set; }
	[Property] public float PositionScale { get; set; }
	[Property] public Vector3 PositionOffset { get; set; }
	[Property] public bool Absolute { get; set; }
	[Property] public bool Invert { get; set; }
	static readonly INoiseField NoiseField = Noise.ValueField( new( Frequency: 1 ) );
	float _time;

	protected override void OnEnabled()
	{
		_time = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta ) => _time += delta;

	protected override void OnParticleCreated( Particle particle )
	{
		var point = (particle.Position + PositionOffset) * PositionScale + Vector3.One * ((_time + TimeOffset) * TimeScale);
		float value = NoiseField.Sample( point.x, point.y, point.z ) * 2 - 1;
		if ( Absolute ) value = System.MathF.Abs( value );
		if ( Invert ) value = 1 - value;
		if ( !Absolute ) value = (value + 1) * 0.5f;
		float fraction = (Range.x + (Range.y - Range.x) * value).Clamp( 0, 1 );
		particle.Age += fraction * (particle.DeathTime - particle.BornTime);
	}
}

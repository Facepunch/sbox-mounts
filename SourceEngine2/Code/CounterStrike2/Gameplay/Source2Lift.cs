using Sandbox;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Lift : Component
{
	[Property] public float Strength { get; set; }
	[Property] public float Duration { get; set; } = 7;

	private static readonly Curve Burn = new( new Curve.Frame( 0.19f, 1 ), new Curve.Frame( 0.49f, 0.29f ), new Curve.Frame( 0.9f, 0 ) );

	private TimeSince started;

	protected override void OnEnabled() => started = 0;

	protected override void OnUpdate()
	{
		var effect = GetComponent<ParticleEffect>();
		if ( effect.IsValid() )
			effect.ForceDirection = Vector3.Up * (Strength * Burn.Evaluate( (started / Duration).Clamp( 0.19f, 0.9f ) ));
	}
}

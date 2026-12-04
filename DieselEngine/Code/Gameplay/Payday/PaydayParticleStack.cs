namespace Diesel;

/// <summary>
/// Predecoded Diesel clocks/channels for worker-local particle state.
/// The engine handles emission, lifetime, pooling and sprite batching.
/// </summary>
[Hide]
public sealed class PaydayParticleStack : ParticleController
{
	internal EffectParticlePlan Plan { get; set; }
	internal Vector3 InheritedVelocity { get; set; }
	internal float AtomAge { get; set; }
	internal float SpriteAspect { get; set; } = 1;
	Transform transform;
	float stepDelta, atomAge;
	const string StateKey = "diesel.stack";

	protected override void OnBeforeStep( float delta )
	{
		transform = WorldTransform;
		stepDelta = delta;
		atomAge = AtomAge;
	}

	protected override void OnParticleCreated( Sandbox.Particle particle )
	{
		var state = Plan.Create( WorldTransform, InheritedVelocity, () => Game.Random.Float() );
		particle.Set( StateKey, state );
		Apply( particle, state, AtomAge );
	}

	protected override void OnParticleStep( Sandbox.Particle particle, float lifeFraction )
	{
		var state = particle.Get<EffectParticlePlan.State>( StateKey );
		if ( state is null ) return;
		Plan.Step( state, transform, atomAge, stepDelta );
		Apply( particle, state, atomAge );
	}

	void Apply( Sandbox.Particle particle, EffectParticlePlan.State state, float time )
	{
		var visual = Plan.Evaluate( state, time );
		particle.Position = state.Position;
		// Diesel integrators already applied velocity; skip native integration.
		particle.Velocity = Vector3.Zero;
		// Undo native texture-aspect scaling for Diesel's explicit width/height.
		particle.Size = new Vector3( Math.Max( 0, visual.Size.x ) / SpriteAspect, Math.Max( 0, visual.Size.y ), 1 );
		particle.Color = new Color( visual.Color.x, visual.Color.y, visual.Color.z );
		particle.Alpha = visual.Alpha;
		particle.Angles = new Angles( 0, 0, visual.Angle );
		particle.Sequence = visual.Frame;
		particle.SequenceTime = Vector3.Zero;
	}
}

using Sandbox;

namespace SourceEngine2.Base;

/// <summary>Scale new particles as the emitting effect ages.</summary>
[Hide]
sealed class ParticleGrowth : ParticleController
{
	[Property] public Curve? Scale { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public Vector2 Range { get; set; }

	float age, duration;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		age = 0;
		duration = Duration > 0 ? Duration : GetComponentInParent<TemporaryEffect>()?.DestroyAfterSeconds ?? 0;
	}

	protected override void OnBeforeStep( float delta ) => age += delta;

	protected override void OnParticleCreated( Particle p )
	{
		if ( Scale is null && duration <= 0 ) return;
		p.Size = p.StartScale *= Scale?.Evaluate( age ) ?? age.Remap( 0, duration, Range.x, Range.y );
	}
}

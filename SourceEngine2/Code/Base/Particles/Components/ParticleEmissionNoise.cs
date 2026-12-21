using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleEmissionNoise : ParticleController
{
	[Property] public ParticleEmitter Emitter { get; set; }
	[Property] public float Minimum { get; set; }
	[Property] public float Maximum { get; set; } = 100;
	[Property] public float Frequency { get; set; } = 1;

	float pending;

	protected override void OnBeforeStep( float delta )
	{
		if ( Emitter is not { Active: true } || delta <= 0 ) return;
		var age = Emitter.time - Emitter.EvaluatedDelay;
		if ( age < 0 || age > Emitter.EvaluatedDuration ) return;
		var noise = Sandbox.Utility.Noise.Perlin( age * Frequency );
		pending += Math.Max( 0, float.Lerp( Minimum, Maximum, noise ) ) * delta;
		var count = (int)pending;
		pending -= count;
		for ( int i = 0; i < count && !ParticleEffect.IsFull; i++ )
			Emitter.Emit( ParticleEffect );
	}
}

using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticlePopulation : ParticleController
{
	[Property] public ParticleEmitter Emitter { get; set; }
	[Property] public ParticleFloat Count { get; set; } = 1;

	protected override void OnBeforeStep( float delta )
	{
		if ( Emitter is not { Active: true } || delta <= 0 ) return;
		var age = Emitter.time - Emitter.EvaluatedDelay;
		if ( age < 0 || age > Emitter.EvaluatedDuration ) return;
		var target = Math.Min( ParticleEffect.MaxParticles, (int)Count.Evaluate( Emitter.Delta, Emitter.EmitRandom ) );
		for ( int i = ParticleEffect.ParticleCount; i < target; i++ )
			Emitter.Emit( ParticleEffect );
	}
}

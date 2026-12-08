using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class SmokeHitPrefab( Base.ParticleEmitterPrefab.Layer[] layers, float speed, float lifeVariation, float minLifeRatio )
	: Base.ParticleEmitterPrefab( layers, Units.InchesPerUnit, false )
{
	protected override void ConfigurePrimaryEmitter( ParticleEffect effect, UnrealParticleEmitter source )
	{
		var puff = effect.GameObject.AddComponent<SmokeHitPuff>();
		puff.Spread = new BBox( source.Velocity.Mins * Units.InchesPerUnit, source.Velocity.Maxs * Units.InchesPerUnit );
		puff.NormalSpeed = speed * Units.InchesPerUnit;
		puff.LifeVariation = lifeVariation;
		puff.MinLifeRatio = minLifeRatio;
	}
}

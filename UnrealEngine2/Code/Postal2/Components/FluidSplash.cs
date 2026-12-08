using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FluidSplash
{
	GameObject visual;
	ParticleEffect effect;
	ParticleEmitter emitter;

	public void Update( GameObject prefab, SceneTraceResult hit, float speed )
	{
		if ( hit.Hit )
		{
			if ( !effect.IsValid() )
			{
				visual = prefab.Clone( hit.HitPosition );
				effect = visual.GetComponentInChildren<ParticleEffect>();
				emitter = visual.GetComponentInChildren<ParticleEmitter>();
			}
			visual.WorldPosition = hit.HitPosition;
			var normal = hit.Normal * speed;
			effect.InitialVelocity = new() { X = new( normal.x - speed, normal.x + speed ), Y = new( normal.y - speed, normal.y + speed ), Z = new( normal.z - speed, normal.z + speed ) };
		}
		if ( emitter.IsValid() ) emitter.Enabled = hit.Hit;
	}

	public void Stop()
	{
		if ( !visual.IsValid() ) return;
		emitter.Enabled = false;
		visual.AddComponent<TemporaryEffect>();
		visual = null;
		effect = null;
		emitter = null;
	}
}

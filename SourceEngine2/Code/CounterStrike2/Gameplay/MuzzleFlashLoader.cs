using Sandbox.Mounting;
using Sandbox;

namespace SourceEngine2.CounterStrike2;

sealed class MuzzleFlashLoader( string star, string gas, float size ) : ResourceLoader
{
	private PrefabFile prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, "Muzzle flash" );
			go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.1f;

			Puff( go, star, 0.1f, 0.9f );
			Puff( go, gas, 0.45f, 0.7f );
			Puff( go, gas, 0.85f, 0.45f );

			var light = go.AddComponent<PointLight>();
			light.LightColor = new Color( 3, 2, 1 );
			light.Radius = 120;
			light.Shadows = false;
		}
		return prefab = builder.Create();
	}

	private void Puff( GameObject parent, string texture, float along, float scale )
	{
		var go = new GameObject( parent, true, "Puff" );
		go.LocalPosition = Vector3.Forward * size * along;

		var effect = go.AddComponent<ParticleEffect>();
		effect.ApplyShape = true;
		effect.ApplyRotation = true;
		effect.Lifetime = 0.07f;
		effect.Scale = size * scale;
		effect.Roll = new ParticleFloat( 0, 360 );
		effect.LocalSpace = 1;
		effect.SheetSequence = true;
		effect.SequenceSpeed = 0;
		effect.SequenceTime = new ParticleFloat( 0.35f, 0.65f );

		var emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Radius = 0;
		emitter.Velocity = 0;
		emitter.Burst = 1;
		emitter.Rate = 0;
		emitter.Loop = false;
		emitter.Duration = 0.1f;

		var sprite = go.AddComponent<ParticleSpriteRenderer>();
		sprite.Sprite = GameResource.Load<Sprite>( $"{texture}/static.sprite" );
		sprite.Additive = true;
		sprite.Lighting = false;
		sprite.RenderOptions.Game = false;
		sprite.RenderOptions.Overlay = true;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
	}
}

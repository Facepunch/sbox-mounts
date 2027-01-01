using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleTravel : Component, ITargetedEffect
{
	[Property] public float Speed { get; set; }
	[Property] public float MaxSpeed { get; set; }

	public void SetTarget( SceneAnchor target )
	{
		var delta = target.Position - WorldPosition;
		float speed = MaxSpeed > Speed ? Game.Random.Float( Speed, MaxSpeed ) : Speed;
		if ( speed <= 0 ) return;

		var effect = GetComponent<ParticleEffect>( true );
		effect.InitialVelocity = delta.Normal * speed;
		effect.Lifetime = delta.Length > 0 ? delta.Length / speed : Scene.FixedDelta;
	}
}

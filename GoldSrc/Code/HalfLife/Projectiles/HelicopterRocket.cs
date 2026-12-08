using Sandbox.Npcs.Layers;

namespace GoldSrc.HalfLife;

[Hide]
public sealed class HelicopterRocket : RocketProjectile
{
	internal const float BlastDamage = 150;
	internal override float LaunchSpeed => 100;
	internal override float Lifetime => float.PositiveInfinity;
	Vector3 _axis;
	float _nextAcceleration = 0.2f;
	internal override float IgnitionDelay => 0.1f;
	internal override float SmokeLifetime => 1.5f;

	internal override void PrepareLaunch()
	{
		if ( Shooter.IsValid() && Shooter.GetComponent<FlyingLayer>() is { } flight ) Velocity += flight.Velocity;
	}

	protected override void OnStart()
	{
		_axis = WorldRotation.Forward;
		if ( Networking.IsHost ) Age = 0;
		if ( !string.IsNullOrEmpty( ModelPath ) ) base.OnStart();
	}

	internal override void Guide()
	{
		if ( Age < _nextAcceleration ) return;
		_nextAcceleration += 0.1f;
		var position = WorldPosition.Abs();
		if ( position.x > 4096 || position.y > 4096 || position.z > 4096 )
		{
			GameObject.Destroy();
			return;
		}
		if ( Velocity.Length < 1800 ) Velocity += _axis * 200;
		if ( Velocity.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( Velocity );
	}

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
	{
		Blast.Detonate( GameObject, Shooter.IsValid() ? Shooter : GameObject, position, normal, Damage, true );
	}

}

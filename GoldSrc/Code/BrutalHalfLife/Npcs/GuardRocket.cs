using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class GuardRocket : RocketProjectile
{
	internal override float LaunchSpeed => 250;
	internal override float IgnitionDelay => 0.4f;
	internal override float SmokeLifetime => 0.5f;
	internal override float Lifetime => 8;
	internal override GameMount EffectMount => ModelMount;
	Vector3 _axis;
	float _accelerationTime;

	internal override void PrepareLaunch()
	{
		_axis = WorldRotation.Forward;
		Velocity += WorldRotation.Up * 80;
	}

	internal override void Guide()
	{
		if ( Age < IgnitionDelay )
		{
			Velocity += Scene.PhysicsWorld.Gravity * (0.5f * Time.Delta);
			return;
		}

		_accelerationTime += Time.Delta;
		while ( _accelerationTime >= 0.006f && Velocity.Length < 1800 )
		{
			Velocity += _axis * 200;
			_accelerationTime -= 0.006f;
		}
		WorldRotation = Rotation.LookAt( Velocity );
	}

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
		=> Blast.Detonate( GameObject, Shooter, position, normal, Damage, true, ModelMount );
}

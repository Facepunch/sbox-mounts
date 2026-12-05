using System;

namespace Source1.Doi;

/// <summary>A shoulder-fired launcher of Day of Infamy. Each shot is a <see cref="Rocket"/> that behaves as its theater entry says.</summary>
public sealed class Launcher : Firearm
{
	float Duration( string activity )
	{
		var model = Setup.ViewModel;
		return model.IsValid() ? WeaponClips.Duration( model, ModelSequences.Of( model ).FindActivity( activity ) ) : 0;
	}

	public override void PrimaryAttack()
	{
		if ( BlockSubmergedShot( true ) || !TakePrimaryAmmo() ) return;
		Launch( AimRay );
		ShootEffects( new ShotEffect() );
		TimeSinceShoot = 0;
		KickView();
		SetNextPrimaryFire( Duration( "ACT_VM_PRIMARYATTACK" ) + 0.5f );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Ray ray )
	{
		if ( Setup.Data is not WeaponData { Payload: { } rocket } ) return;
		var speed = rocket.StartSpeed > 0 ? rocket.StartSpeed : 2000;
		Projectile.Spawn<Rocket>( Attacker, MountContent.OfWeapon( this ), ray.Position, ray.Forward * speed,
			rocket.Damage, rocket.Radius, rocket.Model, rocket.Trail, this );
	}
}

/// <summary>Flies straight, speeding up to its top speed, and goes off where it hits.</summary>
public sealed class Rocket : Projectile
{
	float _top;
	float _acceleration;
	string _particle;
	string _sound;
	protected internal override BlastMode Blast => BlastMode.Traced;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost || !Weapon.IsValid() || WeaponSetup.Of( Weapon )?.Data is not WeaponData { Payload: { } rocket } ) return;
		(_top, _acceleration, _particle, _sound) = (rocket.TopSpeed, rocket.Acceleration, rocket.Particle, rocket.Sound);
	}

	protected override void Steer()
	{
		var speed = Velocity.Length;
		if ( _acceleration <= 0 || speed <= 0 || speed >= _top ) return;
		Velocity = Velocity.Normal * MathF.Min( speed + _acceleration * Time.Delta, _top );
	}

	protected override void Hit( SceneTraceResult tr )
	{
		if ( tr.HasTag( "source1_sky" ) )
		{
			GameObject.Destroy();
			return;
		}
		WorldPosition += tr.Normal * 0.6f;
		Explode( particle: _particle, rotation: Rotation.LookAt( tr.Normal ), sound: _sound );
	}
}

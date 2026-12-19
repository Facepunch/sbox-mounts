using System;

namespace Source1.Doi;

/// <summary>Holding the trigger sprays puffs of flame. The wielder sees the stream at the nozzle; the puffs only exist on the host to do the damage.</summary>
[Title( "DOI Flamethrower" )]
public sealed class Flamethrower : ProjectileWeapon
{
	const float Speed = 2300;
	[Sync] bool Firing { get; set; }
	GameObject _anchor, _flame;
	SoundHandle _loop;
	bool _showingFire;

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
		=> (eye + Rotation.LookAt( forward ).Right * 5, forward * Speed + Game.Random.VectorInCube( 115 ));

	public override void PrimaryAttack()
	{
		if ( IsHeld && !HasPrimaryAmmo() ) return;
		// A nozzle against a wall does not fire, unless the wall is something that can be burned.
		var aim = AimRay;
		var muzzle = aim.Project( 70 ) + Rotation.LookAt( aim.Forward ).Right * 5;
		var trace = Scene.Trace.Ray( aim.Position, muzzle ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "projectile", "trigger" ).Run();
		if ( trace.Hit && trace.GameObject?.GetComponentInParent<IDamageable>() is null )
		{
			Firing = false;
			return;
		}
		Firing = true;
		base.PrimaryAttack();
	}

	protected override void Think()
	{
		base.Think();
		if ( Firing && TimeSinceShoot >= PrimaryDelay && (!HasPrimaryAmmo() || !HasOwner || !Input.Down( "attack1" )) )
			Firing = false;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( shot.NoEvents ) return;
		if ( WeaponModel is ViewModel view ) view.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !IsActive ) return;
		var model = WeaponModel;
		if ( !model.IsValid() || !model.Renderer.IsValid() ) return;
		var data = Setup.Data as WeaponData;
		var anchor = model.Renderer.GetAttachmentObject( "muzzle" );
		if ( anchor.IsValid() && model is ViewModel view ) anchor = view.EffectAnchor( anchor );

		if ( _showingFire == Firing && _anchor == anchor ) return;
		var started = Firing && !_showingFire;
		var stopped = !Firing && _showingFire;
		if ( _flame.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flame );
		_flame = null;
		var particle = model is ViewModel ? data?.Flame?.Particle : data?.Flame?.WorldParticle;
		if ( Firing && anchor.IsValid() && !string.IsNullOrEmpty( particle ) ) _flame = MountedEffects.Attach( particle, anchor, MountContent.OfWeapon( this ) );
		_anchor = anchor;
		_showingFire = Firing;

		if ( started )
		{
			Sounds.PlayWeaponSound( this, "single_shot" );
			if ( Sounds.WeaponSound( this, "shot_loop" ) is { } loop ) _loop = Sounds.PlayWeaponSound( this, loop );
		}
		else if ( stopped )
		{
			_loop?.Stop();
			_loop = null;
			Sounds.PlayWeaponSound( this, "shot_end" );
		}
	}

	protected override void OnDisabled()
	{
		if ( !IsProxy ) Firing = false;
		if ( _flame.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flame );
		_flame = _anchor = null;
		_showingFire = false;
		_loop?.Stop();
		_loop = null;
		base.OnDisabled();
	}
}

/// <summary>A puff of flame. It burns what it passes through once, harder up close.</summary>
[WeaponProjectile( Projectile.Kinds.DoiFlame )]
public sealed class Flame : Projectile
{
	protected override bool HostOnly => true;
	protected override float Lifetime => _lifetime;
	float _lifetime = Game.Random.Float( 0.072f, 0.088f );
	readonly HashSet<GameObject> _burned = [];
	Vector3 _origin, _drift, _jet;
	float _close = 35, _far = 10;

	protected override void OnStart()
	{
		base.OnStart();
		_origin = WorldPosition;
		_jet = Velocity;
		_drift = (Weapon as Flamethrower)?.Owner?.Velocity ?? Vector3.Zero;
		if ( WeaponSetup.Of( Weapon )?.Data is WeaponData { Flame: { } stream } )
		{
			(_close, _far) = (stream.Close, stream.Far);
			// The stream carries about as far as its range, slowing as it goes.
			_lifetime = Math.Clamp( stream.Range / 2300 * 0.28f, 0.05f, 0.5f ) * Game.Random.Float( 0.9f, 1.1f );
		}
	}

	protected override void Steer()
	{
		_jet *= MathF.Pow( 0.89f, Time.Delta / 0.015f );
		Velocity = _jet + _drift + Vector3.Up * 50;
	}

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( 24 );

	protected override SceneTraceResult TraceFlight( SceneTrace trace )
	{
		var hit = trace.Run();
		while ( hit.Hit && hit.GameObject?.GetComponentInParent<IDamageable>() is Component victim )
		{
			trace = trace.IgnoreGameObjectHierarchy( victim.GameObject );
			if ( _burned.Add( victim.GameObject ) )
			{
				// The theater gives damage per second. Each puff stands for one firing interval.
				var damage = MathF.Max( 1, (_origin.Distance( hit.EndPosition ) <= 125 ? _close : _far) * (Weapon?.PrimaryDelay ?? 0.06f) );
				BaseCombatWeapon.ShootBullet( hit, damage, 0, Attacker, Weapon?.GameObject, ["burn"], false );
			}
			hit = trace.Run();
		}
		return hit;
	}

	protected override void Hit( SceneTraceResult tr ) => GameObject.Destroy();
}

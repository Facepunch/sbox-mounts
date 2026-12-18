namespace Source1.Bgt;

[Title( "Flamethrower" )]
public sealed class Flamethrower : ProjectileWeapon, Component.IDamageable.IEvents
{
	[Sync] bool Firing { get; set; }
	GameObject _anchor, _flame;
	SoundHandle _loop;
	string _soundRole;
	bool _showingFire;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
		=> FlameExposure.OnHit( hit, GameObject, accumulateHeat: true );

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
		=> (eye + Rotation.LookAt( forward ).Right * 5, forward * 2300 + Game.Random.VectorInCube( 115 ));

	public override void PrimaryAttack()
	{
		if ( IsHeld && !HasPrimaryAmmo() ) return;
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
		if ( WeaponModel is SourceViewModel view ) view.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !IsActive ) return;
		var model = WeaponModel;
		if ( !model.IsValid() || !model.Renderer.IsValid() ) return;
		var muzzle = model is SourceViewModel ? "flamethrower_muzzle" : "muzzle";
		var anchor = model.Renderer.GetAttachmentObject( Firing ? muzzle : muzzle + "2" );
		if ( !anchor.IsValid() ) return;
		if ( model is SourceViewModel view ) anchor = view.EffectAnchor( anchor );

		if ( _anchor != anchor || _showingFire != Firing )
		{
			if ( _flame.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flame );
			_flame = MountedEffects.Attach( Firing ? "aerosolflame" : "blue_pilotlight", anchor, "bgt" );
			if ( _showingFire && !Firing ) Sounds.PlayWeaponSound( this, "special3" );
			_showingFire = Firing;
			_anchor = anchor;
		}

		var role = Firing ? "single_shot" : Owner.IsValid() && Owner.Velocity.WithZ( 0 ).Length > 1 ? "special2" : "special1";
		if ( role == _soundRole || Sounds.WeaponSound( this, role ) is not { } sound ) return;
		_loop?.Stop();
		_loop = Sounds.PlayWeaponSound( this, sound );
		_soundRole = role;
	}

	protected override void OnDisabled()
	{
		if ( !IsProxy ) Firing = false;
		if ( _flame.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flame );
		_flame = _anchor = null;
		_showingFire = false;
		_loop?.Stop();
		_soundRole = null;
		base.OnDisabled();
	}
}

// The visible stream is attached to the gun. Only the host needs the short-lived damage volumes.
[WeaponProjectile( Projectile.Kinds.BgtFlame )]
public sealed class Flame : Projectile
{
	protected override bool HostOnly => true;
	protected override float Lifetime => _lifetime;
	readonly float _lifetime = Game.Random.Float( 0.072f, 0.088f );
	readonly HashSet<GameObject> _burned = new();
	Vector3 _origin, _drift, _jet;

	protected override void OnStart()
	{
		base.OnStart();
		_origin = WorldPosition;
		_jet = Velocity;
		_drift = (Weapon as Flamethrower)?.Owner?.Velocity ?? Vector3.Zero;
	}

	protected override void Steer()
	{
		_jet *= System.MathF.Pow( 0.89f, Time.Delta / 0.015f );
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
				// The weapon script gives damage per second. Each puff represents one firing interval.
				var scale = _origin.Distance( hit.EndPosition ) <= 125 ? 1.2f : 0.25f;
				var damage = System.MathF.Max( 1, Damage * (Weapon?.PrimaryDelay ?? 0.1f) * scale );
				BaseCombatWeapon.ShootBullet( hit, damage, 0, Attacker, Weapon?.GameObject, ["burn"], false );
			}
			hit = trace.Run();
		}
		return hit;
	}

	protected override void Hit( SceneTraceResult tr ) => GameObject.Destroy();
}

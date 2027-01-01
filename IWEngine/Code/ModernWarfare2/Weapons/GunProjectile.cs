namespace IWEngine.ModernWarfare2;

/// <summary>A rocket or grenade in flight. The host moves it and everyone shows it.</summary>
[Title( "Modern Warfare 2 Projectile" ), Category( "Modern Warfare 2" ), Icon( "rocket" )]
public sealed class GunProjectile : Component
{
	const float LifeTime = 12, SlowestRocket = 1200;
	/// <summary>Launched grenades fall, rockets don't.</summary>
	const float GrenadeGravity = 800;
	const float MostSelfDamage = 100;

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	GameObject _attacker, _weapon;
	Vector3 _velocity;
	TimeSince _age;
	bool _done;

	/// <summary>What it follows, or where it comes down.</summary>
	GameObject _target;
	Vector3 _spot;
	bool _fallsDown;
	const float TurnSpeed = 110, ClimbAngle = 60, FlareRange = 1500;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Kind => Mount?.GetGun( GunName );
	internal string ModelPath => Mount?.FindModel( Kind?.Weapon.ProjectileModel );

	internal static void Launch( GunKind kind, GameObject attacker, GameObject weapon, Vector3 from, Vector3 direction, GameObject target = null, Vector3 spot = default )
	{
		var facing = Rotation.LookAt( direction );
		var projectile = new GameObject( false, $"{kind.Title} Projectile" ) { NetworkMode = NetworkMode.Object };
		projectile.Tags.Add( "projectile" );
		projectile.WorldTransform = new Transform( from + facing * new Vector3( 12, -3, -3 ), facing );
		var component = projectile.AddComponent<GunProjectile>();
		component.GunName = kind.Weapon.Name;
		component._attacker = attacker;
		component._weapon = weapon;
		component._velocity = kind.Lobs ? direction * MathF.Max( kind.Weapon.ProjectileSpeed, 300 ) + Vector3.Up * kind.Weapon.ProjectileLift : direction * MathF.Max( kind.Weapon.ProjectileSpeed, SlowestRocket );
		(component._target, component._spot) = (target, spot);
		projectile.Enabled = true;
		projectile.NetworkSpawn();
	}

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer || Kind is not { } kind ) return;
		GunHit.Prepare( kind );
		Effects.PlayOn( Scene, kind.Weapon.TrailEffect, () => this.IsValid() ? WorldTransform.WithScale( 1 ) : null );
		if ( Mount.FindModel( kind.Weapon.ProjectileModel ) is { } path ) _ = ShowModel( path );
	}

	async Task ShowModel( string path )
	{
		var model = await PreparedModel.LoadAsync( path );
		if ( !this.IsValid() || !model.IsValid() || model.IsError ) return;
		AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Kind is not { } kind ) return;
		if ( _age > LifeTime )
		{
			GameObject.Destroy();
			return;
		}
		if ( kind.Lobs ) _velocity += Vector3.Down * GrenadeGravity * Time.Delta;

		Follow( kind );
		var step = _velocity * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + step ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _attacker )
			.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).Radius( 1 ).UseHitboxes().Run();
		WorldPosition = hit.EndPosition;
		WorldRotation = Rotation.LookAt( _velocity );
		if ( hit.Hit ) Land( kind, hit );
	}

	/// <summary>Turn to what it was locked on. The Javelin climbs first and comes down on it.</summary>
	void Follow( GunKind kind )
	{
		if ( _target.IsValid() && WorldPosition.Distance( _target.WorldPosition ) < FlareRange && _target.GetComponent<SupportCraft>()?.TakesFlare() == true )
		{
			(_target, _spot) = (null, WorldPosition + _velocity.Normal * FlareRange * 2 + Vector3.Random.WithZ( -1 ) * 900);
			_fallsDown = true;
		}
		if ( !_target.IsValid() && _spot == default || _age < 0.15f ) return;
		var to = _target.IsValid() ? _target.WorldPosition : _spot;
		var way = to - WorldPosition;
		if ( kind.HasScreen && !_fallsDown )
		{
			if ( way.WithZ( 0 ).Length < 1000 || _age > 3 ) _fallsDown = true;
			else way = Rotation.FromYaw( way.EulerAngles.yaw ) * Rotation.FromPitch( -ClimbAngle ) * Vector3.Forward;
		}
		var (now, wanted) = (Rotation.LookAt( _velocity ), Rotation.LookAt( way ));
		float off = now.Distance( wanted ), turn = TurnSpeed * (_fallsDown ? 3 : 1) * Time.Delta;
		_velocity = Rotation.Slerp( now, wanted, off < 0.01f ? 1 : MathF.Min( 1, turn / off ) ).Forward * _velocity.Length;
	}

	void Land( GunKind kind, SceneTraceResult hit )
	{
		_done = true;
		var gun = kind.Weapon;
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal, Ground.Of( hit.Surface ) );
		if ( gun.Damage > 0 && hit.GameObject.IsValid() )
		{
			int location = GunHit.LocationOf( hit.Hitbox );
			var damage = new DamageInfo
			{
				Damage = gun.Damage * GunHit.ScaleAt( gun, location ),
				Attacker = _attacker,
				Weapon = _weapon,
				Hitbox = hit.Hitbox,
				Origin = WorldPosition - _velocity.Normal * 32,
				Position = hit.HitPosition,
				Impulse = _velocity.Normal * GunHit.PushOn( hit.GameObject, kind, 0 )
			};
			damage.Tags.Add( "explosion" );
			damage.Tags.Add( Match.DirectTag );
			hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		}
		if ( gun.ExplosionRadius > 0 ) Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, WorldPosition, GameObject, _attacker, _weapon, MostSelfDamage );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Kind is not { } kind || Mount is not { } mount ) return;
		var start = kind.Lobs ? "grenade_explode" : "rocket_explode";
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( kind.Weapon.ExplosionSound, $"{start}_{ground}", $"{start}_default", "grenade_explode_default" ), position );
		var effect = Ground.EffectOf( mount, kind.Lobs ? Ground.Grenade : Ground.Rocket, ground );
		if ( Effects.Play( Scene, Effects.Has( kind.Weapon.ExplosionEffect ) ? kind.Weapon.ExplosionEffect : effect, position, normal ) is null ) BlastEffect.Show( position, normal );
	}
}

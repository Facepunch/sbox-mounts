namespace IWEngine.CallOfDuty2;

/// <summary>A rocket in flight. The host moves it and everyone shows it.</summary>
[Title( "Call of Duty 2 Projectile" ), Category( "Call of Duty 2" ), Icon( "rocket" )]
public sealed partial class GunProjectile : Component
{
	const float LifeTime = 8;
	/// <summary>Rockets fall slowly.</summary>
	const float Gravity = 120;

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	GameObject _attacker, _weapon;
	Vector3 _velocity;
	TimeSince _age;
	bool _done;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Kind => Mount?.GetGun( GunName );
	internal string ModelPath => Kind is { } kind ? Mount.FindModel( kind.Weapon.ProjectileModel ) : null;

	internal static void Launch( GunKind kind, GameObject attacker, GameObject weapon, Vector3 from, Vector3 direction )
	{
		var facing = Rotation.LookAt( direction );
		var projectile = new GameObject( false, $"{kind.Title} Projectile" ) { NetworkMode = NetworkMode.Object };
		projectile.Tags.Add( "projectile" );
		projectile.WorldTransform = new Transform( from + facing * new Vector3( 12, -3, -3 ), facing );
		var component = projectile.AddComponent<GunProjectile>();
		component.GunName = kind.Weapon.Name;
		component._attacker = attacker;
		component._weapon = weapon;
		component._velocity = direction * MathF.Max( kind.Weapon.ProjectileSpeed, 300 ) + Vector3.Up * kind.Weapon.ProjectileLift;
		projectile.Enabled = true;
		projectile.NetworkSpawn();
	}

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer || Kind is not { } kind ) return;
		GunHit.Prepare( kind );
		_hum = Mount.Sounds.Play( kind.Weapon["projectileSound"], GameObject );
		var light = AddComponent<PointLight>();
		light.LightColor = new Color( kind.Weapon.Number( "projectileRed", 1 ), kind.Weapon.Number( "projectileGreen", 1 ), kind.Weapon.Number( "projectileBlue", 1 ) );
		light.Radius = kind.Weapon.Number( "projectileDLight", 200 );
		light.Shadows = false;
		if ( ModelPath is { } path ) _ = ShowModel( path );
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
		_velocity += Vector3.Down * Gravity * Time.Delta;

		var step = _velocity * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + step ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _attacker )
			.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).Radius( 1 ).UseHitboxes().Run();
		WorldPosition = hit.EndPosition;
		WorldRotation = Rotation.LookAt( _velocity );
		if ( hit.Hit ) Land( kind, hit );
	}

	void Land( GunKind kind, SceneTraceResult hit )
	{
		_done = true;
		var gun = kind.Weapon;
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal, MapFiller.GroundOf( hit.GameObject, hit.Surface ) );
		if ( gun.Damage > 0 && hit.GameObject.IsValid() )
		{
			var damage = new DamageInfo
			{
				Damage = gun.Damage,
				Attacker = _attacker,
				Weapon = _weapon,
				Hitbox = hit.Hitbox,
				Origin = WorldPosition - _velocity.Normal * 32,
				Position = hit.HitPosition,
				Impulse = _velocity.Normal * GunHit.PushOn( hit.GameObject, kind, 0 )
			};
			damage.Tags.Add( "explosion" );
			hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		}
		if ( gun.ExplosionRadius > 0 ) Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, WorldPosition, GameObject, _attacker, _weapon, MostSelfDamage, true );
		GameObject.Destroy();
	}

	const float MostSelfDamage = 1000;
	SoundHandle _hum;
	protected override void OnDestroy() => _hum?.Stop();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		mount.Sounds.PlayOn( "rocket_explode", ground, position );
		Effects.Play( Scene, mount.ImpactOf( "rocket_explode", ground ) ?? mount.ImpactOf( "grenade_explode", ground ), position, normal );
	}
}

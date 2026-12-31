using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>What a tank or a Flak shoots. The host moves it and everyone shows it.</summary>
[Hide]
public sealed class VehicleShell : Component
{
	const float LifeTime = 5, Gravity = 200, MostSelfDamage = 1000, WhizReach = 700;

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	Vehicle _vehicle;
	GameObject _attacker, _weapon;
	Vector3 _velocity;
	TimeSince _age;
	bool _done, _heard;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	WeaponFile Weapon => Mount?.GetVehicleGun( GunName );

	internal static void Launch( Vehicle vehicle, WeaponFile gun, GameObject attacker, GameObject weapon, Vector3 from, Vector3 way )
	{
		var shell = new GameObject( false, "Shell" ) { NetworkMode = NetworkMode.Object, WorldTransform = new Transform( from, Rotation.LookAt( way ) ) };
		shell.Flags |= GameObjectFlags.NotSaved;
		shell.Tags.Add( "projectile" );
		var flies = shell.AddComponent<VehicleShell>();
		(flies.GunName, flies._vehicle, flies._attacker, flies._weapon, flies._velocity) = (gun.Name, vehicle, attacker, weapon, way * MathF.Max( 1000, gun.ProjectileSpeed ));
		shell.Enabled = true;
		shell.NetworkSpawn();
	}

	protected override void OnStart()
	{
		_age = 0;
		if ( !Application.IsDedicatedServer && Mount?.FindModel( Weapon?.ProjectileModel ) is { } path ) _ = Show( path );
	}

	async Task Show( string path )
	{
		if ( await PreparedModel.LoadAsync( path ) is { IsValid: true, IsError: false } model && this.IsValid() ) AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnUpdate()
	{
		if ( _heard || Application.IsDedicatedServer || _age < 0.05f || Sound.Listener.Position.Distance( WorldPosition ) > WhizReach ) return;
		_heard = true;
		Mount?.Sounds?.Play( Weapon?["projectileSoundBlend2"], GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Weapon is not { } gun ) return;
		if ( _age > LifeTime )
		{
			GameObject.Destroy();
			return;
		}
		_velocity += Vector3.Down * Gravity * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + _velocity * Time.Delta ).IgnoreGameObjectHierarchy( GameObject ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).Radius( 1.5f ).UseHitboxes();
		if ( _vehicle.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( _vehicle.GameObject );
		var hit = trace.Run();
		WorldPosition = hit.EndPosition;
		WorldRotation = Rotation.LookAt( _velocity );
		if ( hit.Hit ) Land( gun, hit );
	}

	void Land( WeaponFile gun, SceneTraceResult hit )
	{
		_done = true;
		var target = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<IDamageable>() : null;
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal, target is Vehicle ? "vehicle" : MapFiller.GroundOf( hit.GameObject, hit.Surface ) );
		if ( target is not null )
		{
			var damage = new DamageInfo { Damage = gun.Damage, Attacker = _attacker, Weapon = _weapon, Hitbox = hit.Hitbox, Origin = WorldPosition - _velocity.Normal * 200, Position = hit.HitPosition, Impulse = _velocity.Normal * 20000 };
			damage.Tags.Add( "explosion" );
			target.OnDamage( damage );
		}
		if ( gun.ExplosionRadius > 0 ) Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, hit.HitPosition + hit.Normal * 4, GameObject, _attacker, _weapon, MostSelfDamage, true, target );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 at, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		if ( mount.Sounds.FirstOf( $"tank_explode_{ground}", "tank_explode_default", "tank_explode_dirt" ) is { } sound ) mount.Sounds.PlayAt( sound, at );
		Effects.Play( Scene, mount.ImpactOf( "tank_explode", ground ), at, normal );
	}
}

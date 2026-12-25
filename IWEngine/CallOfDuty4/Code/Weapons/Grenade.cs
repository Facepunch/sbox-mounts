namespace ModernWarfare;

/// <summary>A grenade that was thrown and goes off a little later. The host moves it and everyone shows it.</summary>
[Title( "Call of Duty 4 Thrown Grenade" ), Category( "Call of Duty 4" ), Icon( "egg" )]
public sealed class Grenade : Component
{
	const float Gravity = 800, Size = 1.5f, RestSpeed = 45, QuietSpeed = 60, Floor = 0.7f, BodyBounce = 0.2f;
	/// <summary>How much speed is left after hitting something straight on, and after sliding along it.</summary>
	const float StraightBounce = 0.3f, AlongBounce = 0.65f;
	const int MostBounces = 3;
	/// <summary>What it does to whoever it hits before it goes off, and how fast it has to be.</summary>
	const float Bump = 15, BumpSpeed = 250, LeastCooked = 0.3f;

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }

	GameObject _attacker, _passed;
	Vector3 _velocity, _spin, _normal = Vector3.Up;
	string _ground = "default";
	TimeUntil _fuse;
	bool _done, _landed;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Look => Mount?.GetGun( GunName );
	internal string ModelPath => Look is { } look ? Mount.FindModel( look.Weapon.ProjectileModel ) ?? look.WorldModelPath : null;
	/// <summary>Whoever is close to where it lands should run.</summary>
	internal bool IsLive => !_done && Look is { Weapon: { IsSmoke: false, IsFlash: false, IsStun: false } };
	internal GameObject Attacker => _attacker;
	/// <summary>How it was used, on the host: held for a while first, never thrown at all, or left behind by someone who died.</summary>
	internal bool WasCooked { get; private set; }
	internal bool InHand { get; private set; }
	internal bool IsLast { get; set; }

	/// <param name="cooked">For how long it was held with the pin out.</param>
	internal static Grenade Throw( Scene scene, GunKind kind, GameObject attacker, Vector3 from, Vector3 velocity, float cooked = 0 )
	{
		var thing = scene.CreateObject( false );
		thing.Name = kind.Title;
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		thing.WorldTransform = new Transform( from, Rotation.FromYaw( velocity.EulerAngles.yaw ) );
		var grenade = thing.AddComponent<Grenade>();
		(grenade.GunName, grenade._attacker, grenade._velocity, grenade._fuse) = (kind.Weapon.Name, attacker, velocity, float.IsFinite( cooked ) ? Math.Clamp( kind.Weapon.FuseTime - cooked, 0, kind.Weapon.FuseTime ) : kind.Weapon.FuseTime );
		(grenade.WasCooked, grenade.InHand) = (cooked > LeastCooked, cooked >= kind.Weapon.FuseTime);
		grenade._spin = new( Game.Random.Float( 200, 500 ), Game.Random.Float( -120, 120 ), Game.Random.Float( -200, 200 ) );
		thing.Enabled = true;
		thing.NetworkSpawn();
		return grenade;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Look is not { } look ) return;
		if ( _fuse )
		{
			Explode( look );
			return;
		}
		if ( !_landed ) Fly();
	}

	void Fly()
	{
		_velocity += Vector3.Down * Gravity * Time.Delta;
		WorldRotation *= Rotation.From( _spin.x * Time.Delta, _spin.y * Time.Delta, _spin.z * Time.Delta );
		float left = Time.Delta;
		for ( int i = 0; i < MostBounces && left > 0 && !_landed; i++ )
		{
			var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + _velocity * left ).Radius( Size ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _attacker ).IgnoreGameObjectHierarchy( _passed )
				.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile", EnemySoldier.PassableTag ).UseHitboxes().Run();
			if ( hit.StartedSolid )
			{
				Land();
				return;
			}
			WorldPosition = hit.EndPosition;
			if ( !hit.Hit ) return;
			WorldPosition += hit.Normal * 0.1f;
			left *= 1 - hit.Fraction;
			Touch( hit );
		}
	}

	void Touch( SceneTraceResult hit )
	{
		bool flesh = GunHit.IsFlesh( hit.GameObject, hit.Surface );
		if ( !flesh ) (_ground, _normal) = (ModernWarfare.Ground.Of( hit.Surface ), hit.Normal);
		float speed = _velocity.Length, straight = speed > 0 ? Math.Clamp( -Vector3.Dot( _velocity, hit.Normal ) / speed, 0, 1 ) : 1;
		// It loses more the straighter it hits
		_velocity = Vector3.Reflect( _velocity, hit.Normal ) * (flesh ? BodyBounce : MathX.Lerp( AlongBounce, StraightBounce, straight ));
		_spin *= 0.6f;
		if ( flesh )
		{
			_passed = hit.GameObject.Root;
			if ( speed > BumpSpeed )
			{
				var damage = new DamageInfo { Damage = Bump, Attacker = _attacker, Weapon = GameObject, Origin = WorldPosition, Position = hit.HitPosition };
				damage.Tags.Add( Match.DirectTag );
				hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
			}
		}
		if ( speed > QuietSpeed ) Clink( _ground );
		if ( !flesh && hit.Normal.z > Floor && _velocity.Length < RestSpeed ) Land();
	}

	void Land()
	{
		_velocity = Vector3.Zero;
		_landed = true;
	}

	void Explode( GunKind look )
	{
		_done = true;
		var gun = look.Weapon;
		if ( gun.IsSmoke || gun.IsFlash || gun.IsStun )
		{
			if ( gun.IsSmoke ) SmokeCloud.Add( Scene, WorldPosition );
			else Dazes.Spread( Scene, WorldPosition + _normal * 4, gun.ExplosionRadius, gun.IsFlash, GameObject );
			Puff( WorldPosition, GunName );
			GameObject.Destroy();
			return;
		}
		ModernWarfare.Blasts.Hurt( look.Weapon.ExplosionRadius, look.Weapon.ExplosionDamage, look.Weapon.ExplosionEdgeDamage, WorldPosition + _normal * 2, GameObject, _attacker, GameObject, float.MaxValue );
		Burst( WorldPosition, _normal, _ground );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Clink( string ground ) => Mount?.Sounds?.PlayOn( "grenade_bounce", ground, WorldPosition );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Puff( Vector3 position, string name )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || mount.GetGun( name ) is not { Weapon: { } gun } ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( gun.ExplosionSound, gun.IsFlash ? "flashbang_explode_default" : gun.IsStun ? "flashbang_explode_default" : "smokegrenade_explode_default" ), position );
		EffectSystem.Play( Scene, gun.ExplosionEffect, position, Vector3.Up );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		mount.Sounds.PlayOn( "grenade_explode", ground, position );
		EffectSystem.Play( Scene, ModernWarfare.Ground.EffectOf( mount, ModernWarfare.Ground.Grenade, ground ), position, normal );
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer && Look is not null ) _ = Show();
	}

	async Task Show()
	{
		if ( ModelPath is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		AddComponent<SkinnedModelRenderer>().Model = model;
	}
}

namespace ModernWarfareTwo;

/// <summary>A grenade that was thrown and goes off a little later. The host moves it and everyone shows it.</summary>
[Title( "Modern Warfare 2 Thrown Grenade" ), Category( "Modern Warfare 2" ), Icon( "egg" )]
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
	internal bool IsLive => !_done && !IsKnife && !IsMarker && Look is { Weapon: { IsSmoke: false, IsFlash: false, IsStun: false } };
	internal GameObject Attacker => _attacker;
	/// <summary>How it was used, on the host: held for a while first, never thrown at all, or left behind by someone who died.</summary>
	internal bool WasCooked { get; private set; }
	internal bool InHand { get; private set; }
	internal bool IsLast { get; set; }
	/// <summary>Whoever it sticks to, on the host.</summary>
	internal Guid StuckTo { get; private set; }
	GameObject _host;
	Transform _hold;
	bool IsSticky => GunName == GunKind.Semtex;
	bool IsKnife => GunName == GunKind.ThrowingKnife;
	bool IsMarker => GunKind.IsMarker( GunName );
	TimeSince _age = 0;
	const float KnifeStays = 30, KnifeGrab = 40, StuckDamage = 1000, BeepGap = 0.3f;
	TimeUntil _nextBeep = 0;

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
		(grenade.GunName, grenade._attacker, grenade._velocity, grenade._fuse) = (kind.Weapon.Name, attacker, velocity, float.IsFinite( cooked ) ? Math.Clamp( kind.Weapon.FuseTime - cooked, 0, kind.Weapon.FuseTime ) : kind.Weapon.FuseTime);
		(grenade.WasCooked, grenade.InHand) = (cooked > LeastCooked, cooked >= kind.Weapon.FuseTime);
		grenade._spin = new( Game.Random.Float( 200, 500 ), Game.Random.Float( -120, 120 ), Game.Random.Float( -200, 200 ) );
		thing.Enabled = true;
		thing.NetworkSpawn();
		return grenade;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Look is not { } look ) return;
		if ( IsKnife ) TendKnife( look );
		else if ( _fuse )
		{
			Explode( look );
			return;
		}
		if ( _host is not null )
		{
			// Whoever it sticks to can die before it goes off
			if ( _host.IsValid() ) WorldTransform = _host.WorldTransform.ToWorld( _hold ).WithScale( 1 );
			else (_host, _landed) = (null, false);
		}
		if ( IsSticky && _landed && _nextBeep )
		{
			_nextBeep = BeepGap;
			Beep();
		}
		if ( !_landed ) Fly();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Beep() => Mount?.Sounds?.PlayAt( "semtex_warning", WorldPosition );

	/// <summary>It lies around until someone takes it back.</summary>
	void TendKnife( GunKind look )
	{
		if ( _age > KnifeStays )
		{
			_done = true;
			GameObject.Destroy();
			return;
		}
		if ( _landed && Match.Current?.TakeKnife( _attacker, WorldPosition, KnifeGrab ) == true )
		{
			_done = true;
			GameObject.Destroy();
		}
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
		if ( IsKnife )
		{
			Stab( hit, flesh );
			return;
		}
		if ( IsSticky )
		{
			Stick( hit, flesh );
			return;
		}
		if ( !flesh ) (_ground, _normal) = (ModernWarfareTwo.Ground.Of( hit.Surface ), hit.Normal);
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

	void Stick( SceneTraceResult hit, bool flesh )
	{
		Land();
		Clink( flesh ? "flesh" : _ground );
		if ( !flesh ) return;
		(_host, _hold) = (hit.GameObject.Root, hit.GameObject.Root.WorldTransform.ToLocal( WorldTransform ));
		StuckTo = Match.FighterOf( hit.GameObject );
		Match.Current?.Stuck( Match.FighterOf( _attacker ), StuckTo );
	}

	/// <summary>A knife that flies kills whoever it hits, wherever that is.</summary>
	void Stab( SceneTraceResult hit, bool flesh )
	{
		if ( !flesh )
		{
			Land();
			_spin = Vector3.Zero;
			WorldRotation = Rotation.LookAt( -hit.Normal );
			Clink( _ground );
			return;
		}
		_passed = hit.GameObject.Root;
		var way = _velocity.Normal;
		_velocity *= 0.05f;
		var damage = new DamageInfo { Damage = Look?.Weapon.Damage is > 0 and var much ? much : 135, Attacker = _attacker, Weapon = GameObject, Origin = WorldPosition - way * 40, Position = hit.HitPosition, Impulse = way * 4000 };
		damage.Tags.Add( "slash" );
		damage.Tags.Add( Match.DirectTag );
		hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		Cut( hit.GameObject, hit.HitPosition, -way );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Cut( GameObject target, Vector3 at, Vector3 way )
	{
		if ( Mount?.Sounds is not { } sounds ) return;
		sounds.PlayAt( sounds.FirstOf( "melee_knife_stab", "melee_hit" ), at );
		if ( target.IsValid() ) GunHit.Bleed( sounds, target, at, way, true, false, false );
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
		if ( IsMarker )
		{
			Match.Current?.Marked( _attacker, GunName, WorldPosition );
			Puff( WorldPosition, GunName );
			GameObject.Destroy();
			return;
		}
		if ( gun.IsSmoke || gun.IsFlash || gun.IsStun )
		{
			if ( gun.IsSmoke ) SmokeCloud.Add( Scene, WorldPosition );
			else Dazes.Spread( Scene, WorldPosition + _normal * 4, gun.ExplosionRadius, gun.IsFlash, GameObject );
			Puff( WorldPosition, GunName );
			GameObject.Destroy();
			return;
		}
		if ( _host.IsValid() && _host.GetComponentInChildren<IDamageable>() is { } holder )
		{
			var end = new DamageInfo { Damage = StuckDamage, Attacker = _attacker, Weapon = GameObject, Origin = WorldPosition, Position = WorldPosition };
			end.Tags.Add( "explosion" );
			end.Tags.Add( Match.StuckTag );
			holder.OnDamage( end );
		}
		ModernWarfareTwo.Blasts.Hurt( look.Weapon.ExplosionRadius, look.Weapon.ExplosionDamage, look.Weapon.ExplosionEdgeDamage, WorldPosition + _normal * 2, GameObject, _attacker, GameObject, float.MaxValue );
		Burst( WorldPosition, _normal, _ground );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Clink( string ground ) => Mount?.Sounds?.PlayOn( "grenade_bounce", ground, WorldPosition );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Puff( Vector3 position, string name )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || mount.GetGun( name ) is not { Weapon: { } gun } ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( gun.ExplosionSound, gun.IsFlash ? "flashbang_explode_default" : gun.IsStun ? "concussion_explode_default" : "smokegrenade_explode_default" ), position );
		EffectSystem.Play( Scene, GunKind.IsMarker( name ) ? "smoke/signal_smoke_airdrop" : gun.ExplosionEffect, position, Vector3.Up );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		mount.Sounds.PlayOn( "grenade_explode", ground, position );
		EffectSystem.Play( Scene, ModernWarfareTwo.Ground.EffectOf( mount, ModernWarfareTwo.Ground.Grenade, ground ), position, normal );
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

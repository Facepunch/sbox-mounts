namespace ModernWarfareTwo;

/// <summary>A shell or rocket from something that a player called. The host moves it and everyone shows it.</summary>
[Hide]
public sealed class SupportRound : Component
{
	const float LifeTime = 8;

	/// <summary>The game's weapon that it comes from.</summary>
	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	GameObject _attacker, _source;
	TimeSince _age = 0;
	bool _done;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	Formats.ZoneWeapon Gun => Mount?.WeaponOf( GunName );
	bool IsRocket => Gun?.ProjectileModel is "projectile_hellfire_missile" or "projectile_stinger_missile";

	internal static void Launch( Scene scene, string gun, Vector3 from, Vector3 way, GameObject attacker, GameObject source, string kind, int life )
	{
		if ( Mount?.WeaponOf( gun ) is null ) return;
		var thing = scene.CreateObject( false );
		thing.Name = "Support Round";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		thing.WorldTransform = new Transform( from, Rotation.LookAt( way ) );
		var round = thing.AddComponent<SupportRound>();
		(round.GunName, round._attacker, round._source) = (gun, attacker, source);
		SupportFire.On( thing, gun, kind, life );
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Gun is not { } gun ) return;
		Mount.Sounds.PlayAt( gun.FireSound, WorldPosition );
		if ( IsRocket || gun.TrailEffect is not null ) EffectSystem.PlayOn( Scene, gun.TrailEffect ?? "smoke/smoke_geotrail_hellfire", () => this.IsValid() ? WorldTransform.WithScale( 1 ) : null );
		if ( IsRocket ) _ = SupportCraft.ShowModel( GameObject, gun.ProjectileModel );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Gun is not { } gun ) return;
		if ( _age > LifeTime )
		{
			GameObject.Destroy();
			return;
		}
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + WorldRotation.Forward * MathF.Max( gun.ProjectileSpeed, 1000 ) * Time.Delta ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _source ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).UseHitboxes().Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return;
		_done = true;
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal, Ground.Of( hit.Surface ) );
		// Those of helicopters have more at the edge than in the middle in the game's files, as its own code never looks at it
		float most = MathF.Max( gun.ExplosionDamage, 100 ), edge = gun.ExplosionEdgeDamage <= most ? gun.ExplosionEdgeDamage : 50;
		if ( hit.GameObject.GetComponentInParent<IDamageable>() is { } victim )
		{
			var damage = new DamageInfo { Damage = gun.Damage, Attacker = _attacker, Weapon = GameObject, Origin = WorldPosition, Position = hit.HitPosition };
			damage.Tags.Add( "explosion" );
			victim.OnDamage( damage );
		}
		Blasts.Hurt( gun.ExplosionRadius, most, edge, hit.HitPosition + hit.Normal * 6, GameObject, _attacker, GameObject, float.MaxValue );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || Gun is not { } gun ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( gun.ExplosionSound, $"rocket_explode_{ground}", "rocket_explode_default" ), position );
		if ( gun.ExplosionRadius < 64 ) GunHit.Strike( Scene, mount, ModernWarfareTwo.Ground.Piercing, null, position, normal, true );
		EffectSystem.Play( Scene, EffectSystem.Has( gun.ExplosionEffect ) ? gun.ExplosionEffect : ModernWarfareTwo.Ground.EffectOf( mount, ModernWarfareTwo.Ground.Rocket, ground ), position, normal );
		StrikePlane.Shake( Scene, position, gun.ExplosionRadius * 4 );
	}
}

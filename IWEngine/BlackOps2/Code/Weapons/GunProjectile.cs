namespace BlackOps2;

/// <summary>A rocket, grenade or ray gun bolt in flight. The host moves it and everyone shows it.</summary>
[Title( "Black Ops II Projectile" ), Category( "Black Ops II" ), Icon( "rocket" )]
public sealed partial class GunProjectile : Component
{
	const float LifeTime = 8;
	/// <summary>Launched grenades fall, rockets and bolts don't.</summary>
	const float GrenadeGravity = 800;
	const string DefaultBlast = "explosions/fx_default_explosion";

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	GameObject _attacker, _weapon;
	Vector3 _velocity;
	TimeSince _age;
	bool _done;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Kind => Mount?.GetGun( GunName );

	internal static void Launch( GunKind kind, GameObject attacker, GameObject weapon, Vector3 from, Vector3 direction, Zombie target = null, int level = 1 )
	{
		var facing = Rotation.LookAt( direction );
		var projectile = new GameObject( false, $"{kind.Title} Projectile" ) { NetworkMode = NetworkMode.Object };
		projectile.Tags.Add( "projectile" );
		projectile.WorldTransform = new Transform( from + facing * new Vector3( 12, -3, -3 ), facing );
		var component = projectile.AddComponent<GunProjectile>();
		component.GunName = kind.Weapon.Name;
		component._attacker = attacker;
		component._weapon = weapon;
		(component._target, component._level) = (target, level);
		component._velocity = direction * (kind.Special == Special.None ? kind.Weapon.ProjectileSpeed : SpeedOf( kind, level )) + (component.Falls( kind ) && kind.Special == Special.Fire ? Vector3.Up * FireLift : 0);
		projectile.Enabled = true;
		projectile.NetworkSpawn();
	}

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer || Kind is not { } kind ) return;
		GunHit.Prepare( kind );
		EffectSystem.PlayOn( Scene, kind.Special == Special.Acid ? DartTrail : kind.Weapon.TrailEffect, () => this.IsValid() ? WorldTransform.WithScale( 1 ) : null );
		if ( kind.IsRayGun )
		{
			var color = GunHit.FlashColor( kind ) ?? Color.Green;
			var light = AddComponent<PointLight>();
			light.LightColor = color * 4;
			light.Radius = 160;
			light.Shadows = false;
			var glow = AddComponent<ModelRenderer>();
			glow.Model = Model.Sphere;
			glow.Tint = color;
			glow.RenderType = ModelRenderer.ShadowRenderType.Off;
			glow.MaterialOverride = GlowMaterial( color );
			WorldScale = new Vector3( 0.3f, 0.05f, 0.05f );
		}
		else if ( Mount.FindModel( kind.Special == Special.Acid ? DartModel : kind.Weapon.ProjectileModel ) is { } path ) _ = ShowModel( path );
	}

	static Material GlowMaterial( Color color )
	{
		var material = Material.Create( "bo2_bolt", "shaders/standard.shader", false );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tColor", Texture.White );
		material.Set( "g_tSelfIllumMask", Texture.White );
		material.Set( "g_flSelfIllumBrightness", 4 );
		material.Set( "g_vSelfIllumTint", color );
		return material;
	}

	async Task ShowModel( string path )
	{
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( !this.IsValid() || !model.IsValid() || model.IsError ) return;
		AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsProxy && _stuck ) HoldOn();
		if ( IsProxy || _done || Kind is not { } kind ) return;
		SeekTarget();
		if ( _age > LifeTime )
		{
			GameObject.Destroy();
			return;
		}
		if ( Falls( kind ) ) _velocity += Vector3.Down * (kind.Special == Special.Fire ? LobGravity : GrenadeGravity) * Time.Delta;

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
		if ( kind.Special != Special.None )
		{
			LandSpecial( kind, hit );
			return;
		}
		var gun = kind.Weapon;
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
			damage.Tags.Add( "bullet" );
			GunHit.Mark( damage.Tags, location, hit.Hitbox );
			hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		}
		if ( gun.ExplosionRadius > 0 ) Blasts.Hurt( gun, GameObject, _attacker, _weapon, MostSelfDamage );
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal );
		GameObject.Destroy();
	}

	const float MostSelfDamage = 60;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || Kind is not { } kind || Mount is not { } mount || BurstSpecial( kind, position, normal ) ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( kind.Weapon.ExplosionSound, kind.IsRayGun ? "wpn_rgun_exp" : "wpn_grenade_explode" ), position );
		if ( EffectSystem.Play( Scene, EffectSystem.Has( kind.Weapon.ExplosionEffect ) || kind.IsRayGun ? kind.Weapon.ExplosionEffect : DefaultBlast, position, normal ) is not null ) return;
		BlastEffect.Show( Scene, position, normal, kind.IsRayGun ? GunHit.FlashColor( kind ) : null );
	}
}

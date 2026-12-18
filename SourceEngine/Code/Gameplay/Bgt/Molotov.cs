namespace Source1.Bgt;

public sealed class Molotov : ThrownWeapon
{
	protected override Projectile.Kinds Kind => Projectile.Kinds.BgtMolotov;
	GameObject _anchor, _flame;
	SoundHandle _wick;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !IsActive || WeaponModel is not { } model || !model.Renderer.IsValid() ) return;
		var view = model as SourceViewModel;
		var anchor = Released ? null : model.Renderer.GetAttachmentObject( view.IsValid() ? view.MuzzleAttachment : "muzzle" );
		if ( view.IsValid() && anchor.IsValid() ) anchor = view.EffectAnchor( anchor );
		if ( anchor == _anchor ) return;
		_flame?.Destroy();
		_anchor = anchor;
		_wick?.Stop();
		if ( !anchor.IsValid() ) return;
		_flame = MountedEffects.Attach( "molotovflame", anchor, "bgt" );
		if ( Sounds.WeaponSound( this, "special1" ) is { } burn ) _wick = Sounds.PlayWeaponSound( this, burn );
	}

	protected override void OnDisabled()
	{
		_flame?.Destroy();
		_anchor = null;
		_wick?.Stop();
		base.OnDisabled();
	}
}

[WeaponProjectile( Projectile.Kinds.BgtMolotov, Model = "models/weapons/w_models/w_molotov.mdl" )]
public sealed class MolotovBottle : ThrownProjectile, Component.ICollisionListener
{
	bool _broken;
	SoundHandle _wick;

	protected override void AttachTrail( Vector3 tail )
	{
		MountedEffects.Attach( "molotovflame", Visual, MountName, new Transform( tail ) );
		if ( Sounds.Sound( "Weapon_Molotov.Burn", MountName ) is { } burn ) _wick = GameObject.PlaySound( burn );
	}

	protected override void OnDisabled()
	{
		_wick?.Stop();
		base.OnDisabled();
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _broken || collision.Other.GameObject.Root == LaunchIgnoreRoot?.Root ) return;
		_broken = true;
		var normal = collision.Contact.Normal;
		if ( normal.Dot( WorldPosition - collision.Contact.Point ) < 0 ) normal = -normal;
		var point = collision.Contact.Point + normal;
		if ( !SourceWaterMap.IsUnderwater( Scene, point ) )
		{
			var go = new GameObject( false, "Molotov fire" );
			go.WorldTransform = new Transform( point, Rotation.LookAt( normal ) );
			var fire = go.AddComponent<MolotovFire>();
			fire.Attacker = Attacker;
			fire.Radius = Radius;
			fire.ImpactDamage = Damage;
			go.Enabled = true;
			go.NetworkSpawn( true, null );
		}
		GameObject.Destroy();
	}
}

[Hide]
public sealed class MolotovFire : Component, Component.IDamageable.IEvents
{
	[Property] public GameObject Attacker { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float ImpactDamage { get; set; }
	TimeSince _age;
	TimeUntil _tick;
	SoundHandle _burn;

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit ) => FlameExposure.OnHit( hit, GameObject );

	protected override void OnStart()
	{
		_age = 0;
		if ( Networking.IsHost ) Burn( ImpactDamage );
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "molotov_explosion", WorldTransform, "bgt" );
		MountedEffects.Attach( "molotov_surface", GameObject, "bgt" );
		if ( Sounds.Sound( "Weapon_Molotov.Explode", "bgt" ) is { } burst ) Sound.Play( burst, WorldPosition );
		if ( Sounds.Sound( "Weapon_Molotov.Burn", "bgt" ) is { } burn ) _burn = GameObject.PlaySound( burn );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _age >= 2 ) { GameObject.Destroy(); return; }
		if ( _tick > 0 ) return;
		_tick = 0.1f;
		Burn( 1 );
	}

	void Burn( float damage )
	{
		var targets = new HashSet<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, Radius ) ) )
		{
			var victim = obj.GetComponentInParent<IDamageable>() as Component;
			if ( !victim.IsValid() || !targets.Add( victim.GameObject ) ) continue;
			var target = Npcs.CapturePoint( victim.GameObject );
			var hit = Scene.Trace.Ray( WorldPosition, target ).WithoutTags( "trigger" ).Run();
			if ( !hit.Hit || hit.GameObject.GetComponentInParent<IDamageable>() != victim as IDamageable ) continue;
			BaseCombatWeapon.ShootBullet( hit, damage, 0, Attacker, GameObject, ["burn"], false );
		}
	}

	protected override void OnDisabled() => _burn?.Stop();
}

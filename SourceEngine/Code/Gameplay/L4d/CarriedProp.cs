namespace Source1.L4d;

public sealed class CarriedProp : Weapon, Component.IDamageable
{
	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<SurvivorShove>().Swing();

	Vector3? _throwDirection;
	[Sync( SyncFlags.FromHost )] float DamageTaken { get; set; }
	TimeUntil? _detonate;
	GameObject _attacker;
	Model Model => GetComponent<ModelCollider>( true )?.Model;
	internal override bool UseDefaultMuzzleFlash => false;

	public override void PrimaryAttack() => Throw();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw()
	{
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this ) return;
		_throwDirection = AimRay.Forward;
		Inventory.Drop( this );
		_throwDirection = null;
	}

	protected override bool OnHolstering( BaseInventoryItem next )
	{
		if ( !base.OnHolstering( next ) ) return false;
		if ( Networking.IsHost && Inventory.IsValid() ) Inventory.Drop( this );
		return true;
	}

	protected override bool OnDrop()
	{
		var aim = AimRay;
		var trace = Scene.Trace.Ray( aim, 20 ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).Run();
		if ( !base.OnDrop() ) return false;
		WorldPosition = trace.Hit ? trace.EndPosition - aim.Forward * 2 : aim.Project( 20 );
		return true;
	}

	protected override void StartDrop( Vector3 velocity )
	{
		base.StartDrop( velocity );
		if ( GetComponent<Rigidbody>( true ) is not { } body ) return;
		body.Velocity = body.AngularVelocity = Vector3.Zero;
		if ( _throwDirection is not { } direction ) return;
		// Stock scales the throw impulse with mass between 0.5 and 15 kg.
		var mass = body.Mass.Clamp( 0.5f, 15 );
		var scale = 0.5f + (mass - 0.5f) * (3.5f / 14.5f);
		body.ApplyImpulse( direction * (2500 * scale) );
		body.AngularVelocity = Vector3.Random * (10 * scale).DegreeToRadian();
	}

	protected override bool OnAdding( BaseInventoryComponent inventory ) => !_detonate.HasValue && base.OnAdding( inventory );

	public void OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Inventory.IsValid() || _detonate.HasValue || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		var model = Model;
		if ( !model.IsValid() || model.Data.Health <= 0 || model.GetData<PropDamageModifiers>() is not { } prop ) return;
		var scale = hit.Tags.Has( DamageTags.Melee ) || hit.Tags.Has( "club" ) ? prop.Club
			: hit.Tags.Has( DamageTags.Explosion ) ? prop.Explosive : hit.Tags.Has( DamageTags.Bullet ) ? prop.Bullet : 1;
		DamageTaken += hit.Damage * scale;
		if ( DamageTaken < model.Data.Health ) return;
		_attacker = hit.Attacker;
		_detonate = prop.ExplosionDelay;
		if ( !string.IsNullOrEmpty( prop.ExplosionBuildup ) ) PlaySound( prop.ExplosionBuildup );
		if ( prop.ExplosionDelay <= 0 ) BreakContainer();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost && _detonate is { } end && end <= 0 && !GameObject.IsDestroyed ) BreakContainer();
	}

	void BreakContainer()
	{
		var origin = Model.PhysicsBounds.Transform( WorldTransform ).Center;
		if ( Model.GetData<PropDamageModifiers>().ExplosionType == "molotov" )
		{
			var floor = Scene.Trace.Ray( origin, origin + Vector3.Down * 128 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( floor.Hit && floor.Normal.z > 0.5f && !SourceWaterMap.IsUnderwater( Scene, floor.EndPosition + Vector3.Up ) )
				Inferno.Ignite( floor.EndPosition + Vector3.Up, _attacker );
		}
		else
		{
			var data = Model.Data;
			var damage = data.ExplosionDamage > 0 ? data.ExplosionDamage : 25;
			var radius = data.ExplosionRadius > 0 ? data.ExplosionRadius : 400;
			Hl2.NpcBlast.RadiusDamage( Scene, origin, radius, damage, _attacker, [DamageTags.Explosion], GameObject, pushProps: true );
			ExplosionEffect.Shake( origin, 50, 750 );
			Projectile.ExplosionEffects( origin, "l4d", SourceWaterMap.ExplosionDepth( Scene, origin ) ?? -1,
				damage, "weapon_pipebomb", Rotation.Identity, "PropaneTank.Burst" );
		}
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "l4d" ) is { } sound ) GameObject.PlaySound( sound );
	}
}

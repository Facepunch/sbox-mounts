namespace Source1.BlackMesa;

/// <summary>weapon_tripmine: places a laser mine on the surface in front of the player.</summary>
public sealed class Tripmine : Weapon
{
	const float PlacementReach = 128;
	TimeUntil _nextPlacement;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanPrimaryAttack() => !IsDeploying && _nextPlacement <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Place();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Place()
	{
		if ( !IsActive || !HasOwner || _nextPlacement > 0 || !HasPrimaryAmmo() ) return;
		var hit = Scene.Trace.Ray( AimRay, PlacementReach ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "source1_sky", "projectile" ).Run();
		if ( !hit.Hit || hit.StartedSolid || hit.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true
			|| hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true || !TakePrimaryAmmo() ) return;
		PlacedTripmine.Place( Attacker, MountContent.OfWeapon( this ), hit, this );
		Present();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Present()
	{
		TimeSinceShoot = 0;
		var duration = 1f;
		if ( WeaponModel is ViewModel view )
		{
			view.OnAttack();
			if ( Setup.ViewModel is { } model && WeaponClips.Duration( model, "place" ) is > 0 and var clip ) duration = clip;
		}
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		_nextPlacement = duration;
		SetNextFire( duration );
		PostWeaponEvent( WeaponEvents.Attack );
		_ = Redraw( duration );
	}

	async Task Redraw( float after )
	{
		await GameTask.DelaySeconds( after );
		if ( !this.IsValid() || !IsActive ) return;
		if ( !HasPrimaryAmmo() )
		{
			if ( Networking.IsHost && Inventory.IsValid() ) Inventory.Remove( this );
			return;
		}
		WeaponModel?.OnDeploy();
	}
}

/// <summary>A laser tripmine. It arms a second after it is placed, and goes off when its beam is broken or it is shot.</summary>
public sealed class PlacedTripmine : Projectile, Component.IDamageable
{
	const float BeamLength = 4096;
	// Black Mesa's mine powers up for a couple of seconds before its beam comes on.
	const float ArmDelay = 2.5f;
	const float TriggerDelay = 0.3f;
	const float SurfaceOffset = 2;
	const int ActiveLimit = 10;

	[Sync( SyncFlags.FromHost )] public bool Armed { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Triggered { get; private set; }
	[Sync( SyncFlags.FromHost )] Vector3 BeamEnd { get; set; }
	TimeUntil _armAt;
	TimeUntil _tripAt;
	LineRenderer _beam;

	public float Health { get; set; } = 1;
	public float MaxHealth => 1;
	protected override bool CanCollide => false;
	protected override float Lifetime => 3600;
	protected internal override BlastMode Blast => BlastMode.Traced;
	Vector3 _emitter = Vector3.Forward * 7;
	// The mine's beam leaves its "Beam" attachment, along the model's forward axis.
	Vector3 BeamStart => WorldTransform.PointToWorld( _emitter );

	internal static void Place( GameObject attacker, string mount, SceneTraceResult surface, BaseCombatWeapon weapon )
	{
		var orientation = Rotation.LookAt( surface.Normal );
		var mine = Spawn<PlacedTripmine>( attacker, mount, surface.EndPosition + surface.Normal * SurfaceOffset, Vector3.Zero, 150, 300,
			"models/weapons/w_tripmine.mdl", weapon: weapon, rotation: orientation );
		if ( !mine.IsValid() ) return;
		mine._armAt = ArmDelay;
		BeamEffect.PlaySound( "grenade_tripmine.WarmUp", mine.WorldPosition, mount );
		foreach ( var old in mine.Scene.GetAllComponents<PlacedTripmine>().Where( x => x != mine && x.Attacker == attacker && !x.Triggered )
			.OrderBy( x => (float)x.Age ).Skip( ActiveLimit - 1 ).ToArray() )
			old.GameObject.Destroy();
	}

	protected override void OnStart()
	{
		base.OnStart();
		// Something solid for bullets to hit, so the mine can be shot.
		var box = GameObject.AddComponent<BoxCollider>();
		box.Scale = new Vector3( 8, 20, 20 );
		box.Static = true;
		if ( Model.Load( $"mount://{MountName}/{ModelPath}.vmdl" )?.Attachments.Get( "Beam" ) is { } beam )
			_emitter = beam.LocalTransform.Position;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost ) return;
		if ( Triggered )
		{
			if ( _tripAt <= 0 ) Explode();
			return;
		}
		if ( !Armed )
		{
			if ( _armAt > 0 ) return;
			Armed = true;
			BeamEffect.PlaySound( "grenade_tripmine.Activate", WorldPosition, MountName );
		}
		var hit = Scene.Trace.Ray( BeamStart, BeamStart + WorldRotation.Forward * BeamLength ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile" ).UseHitboxes().Run();
		BeamEnd = hit.EndPosition;
		var target = hit.GameObject;
		if ( target.IsValid() && (target.GetComponentInParent<PlayerController>().IsValid() || target.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid())
			&& Npcs.HealthOf( target ) is not { Health: <= 0 } )
			Trigger();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		if ( !Armed || Triggered )
		{
			if ( _beam.IsValid() ) _beam.Enabled = false;
			return;
		}
		_beam ??= MountedEffects.AddBeam( GameObject, "sprites/laserbeam", MountName );
		if ( _beam.IsValid() ) MountedEffects.SetBeam( _beam, BeamStart, BeamEnd, 0.35f, 160, Color.Red );
	}

	void Trigger()
	{
		if ( Triggered ) return;
		Triggered = true;
		_tripAt = TriggerDelay;
	}

	void Component.IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && damage.Damage > 0 ) Trigger();
	}
}

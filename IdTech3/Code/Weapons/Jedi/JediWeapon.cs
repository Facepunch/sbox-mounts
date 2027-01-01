namespace IdTech3.jedi;

/// <summary>Inventory weapon with host-authoritative projectiles, ammunition and charging.</summary>
[Hide]
public abstract partial class JediWeapon : BaseCombatWeapon
{
	public abstract JediWeaponId WeaponId
	{
		get;
	}
	public JediWeaponDefinition Definition => JediWeapons.Get( WeaponId );
	[Property, Hide] public string ModelOverridePath { get; set; }
	protected virtual Model PickupModel => Model.Load( ModelOverridePath ?? Definition.ModelPath );
	private TimeUntil hostNextFire;
	private TimeSince hostChargeAge;
	private bool hostCharging, hostChargeSecondary;
	private bool charging, chargeSecondary;
	private TimeSince chargeAge;
	private bool zoomed;
	private GameObject lockedTarget;
	private TimeSince lockAge;

	public virtual void Configure()
	{
		var d = Definition;
		DisplayName = d.Title;
		Value = (int)d.Id + 10;
		PreferredSlot = d.Id == JediWeaponId.StunBaton ? 0 : d.Id is JediWeaponId.BlasterPistol or JediWeaponId.Bryar ? 1 : d.Id is JediWeaponId.Thermal or JediWeaponId.TripMine or JediWeaponId.DetPack ? 4 : 2;
		SlotOrder = (int)d.Id;
		UsesAmmo = d.Ammo != "none" && d.Id != JediWeaponId.BlasterPistol;
		UsableByNpcs = JediNpcTemplate.AllowedWeapons.Contains( WeaponId );
		UsesClips = false;
		AutoReload = false;
		StartingAmmo = d.PickupAmmo;
		PrimaryDelay = d.PrimaryMilliseconds / 1000f;
		SecondaryDelay = d.SecondaryMilliseconds / 1000f;
		PrimaryAutomatic = SecondaryAutomatic = true;
		DeployTime = .25f;
		HoldType = d.Id is JediWeaponId.BlasterPistol or JediWeaponId.Bryar ? "pistol" : d.Id == JediWeaponId.StunBaton ? "melee" : "rifle";
		HoldFallback = "rifle";
		if ( UsesAmmo )
			PrimaryAmmoType = SecondaryAmmoType = GameResource.Load<BaseAmmoResource>( JediWeapons.AmmoPath( d.Ammo ) );
		Ballistics = new()
		{
			Damage = d.Damage,
			Range = 8192
		};
	}

	protected override async Task OnLoad()
	{
		await base.OnLoad();
		await Sandbox.Mounting.Directory.Mount( "jediacademy" );
		if ( ModelOverridePath?.StartsWith( "mount://jk2/", StringComparison.Ordinal ) == true )
			await Sandbox.Mounting.Directory.Mount( "jk2" );
		if ( !IsValid )
			return;
		// Presentation and shared ammo must be resolved on clients too.
		if ( UsesAmmo )
			PrimaryAmmoType = SecondaryAmmoType = GameResource.Load<BaseAmmoResource>( JediWeapons.AmmoPath( Definition.Ammo ) );
		if ( GetComponent<SkinnedModelRenderer>() is { } renderer )
			renderer.Model = PickupModel;
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var existing = inventory.Items.OfType<JediWeapon>().FirstOrDefault( x => x.WeaponId == WeaponId && x != this );
		if ( existing == null )
			return true;
		if ( UsesAmmo && StartingAmmo > 0 && inventory.GiveAmmo( PrimaryAmmoType, StartingAmmo ) > 0 )
			GameObject.Destroy();
		return false;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		if ( UsesAmmo && StartingAmmo > 0 )
		{
			inventory.GiveAmmo( PrimaryAmmoType, StartingAmmo );
			StartingAmmo = 0;
		}
		base.OnAdded( inventory );
		Motion?.NotifyPickup();
	}

	public override bool HasSecondaryAmmo() => !UsesAmmo || GetReserveAmmo( PrimaryAmmoType ) >= Definition.SecondaryCost;
	public override bool HasPrimaryAmmo() => !UsesAmmo || GetReserveAmmo( PrimaryAmmoType ) >= Definition.PrimaryCost;
	protected override bool WantsReload() => false;
	protected override bool WantsPrimaryAttack() => !Definition.Charges( false, zoomed ) && !charging && base.WantsPrimaryAttack();
	protected override bool WantsSecondaryAttack() => !Definition.Charges( true ) && !charging && (WeaponId == JediWeaponId.Disruptor ? Input.Pressed( "attack2" ) : base.WantsSecondaryAttack());

	protected override void OnControl()
	{
		bool primaryCharge = Definition.Charges( false, zoomed );
		bool secondaryCharge = Definition.Charges( true );
		if ( !charging && NextPrimaryFire <= 0 && NextSecondaryFire <= 0 &&
			((primaryCharge && Input.Down( "attack1" )) || (secondaryCharge && Input.Down( "attack2" ))) )
		{
			chargeSecondary = secondaryCharge && Input.Down( "attack2" );
			if ( chargeSecondary ? HasSecondaryAmmo() : HasPrimaryAmmo() )
			{
				charging = true;
				chargeAge = 0;
				BeginCharge( chargeSecondary );
			}
		}
		if ( charging )
		{
			if ( WeaponId == JediWeaponId.RocketLauncher )
				UpdateLock();
			bool held = Input.Down( chargeSecondary ? "attack2" : "attack1" );
			int maximum = chargeSecondary ? Definition.AltMaxCharge : Definition.MaxCharge;
			bool automaticRelease = maximum > 0 && WeaponId != JediWeaponId.Disruptor && chargeAge * 1000 >= maximum;
			if ( !held || automaticRelease )
			{
				charging = false;
				bool releasedSecondary = chargeSecondary || (WeaponId == JediWeaponId.Disruptor && zoomed);
				Launch( AimRay, releasedSecondary );
				SetNextFire( (releasedSecondary ? Definition.SecondaryMilliseconds : Definition.PrimaryMilliseconds) / 1000f );
			}
			return;
		}
		base.OnControl();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void BeginCharge( bool secondary )
	{
		if ( hostCharging || hostNextFire > 0 || (IsHeld && !IsActive) )
			return;
		if ( !Definition.Charges( secondary, WeaponId == JediWeaponId.Disruptor ) )
			return;
		hostCharging = true;
		hostChargeSecondary = secondary;
		hostChargeAge = 0;
		PresentCharge();
	}

	private void UpdateLock()
	{
		var hit = Scene.Trace.Ray( AimRay.Position, AimRay.Position + AimRay.Forward * 2048 ).UseHitboxes().IgnoreGameObjectHierarchy( Owner?.GameObject ).WithoutTags( "jedi_projectile", "trigger" ).Run();
		var target = hit.GameObject?.GetComponentInParent<PlayerController>()?.GameObject;
		if ( target != lockedTarget )
		{
			lockedTarget = target;
			lockAge = 0;
		}
	}

	public override void PrimaryAttack() => Launch( AimRay, false );
	public override void SecondaryAttack()
	{
		if ( WeaponId == JediWeaponId.Disruptor )
		{
			zoomed = !zoomed;
			SetNextFire( .2f );
			return;
		}
		Launch( AimRay, true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void Launch( Ray ray, bool secondary )
	{
		if ( !ray.Position.IsFinite || !ray.Forward.IsFinite || ray.Forward.Length < .9f || (IsHeld && !IsActive) )
			return;
		if ( Owner.IsValid() && (ray.Position.Distance( Owner.EyePosition ) > 96 || ray.Forward.Dot( Owner.EyeTransform.Forward ) < .5f) )
			return;
		float seconds = hostCharging ? hostChargeAge : 0;
		bool actualSecondary = hostCharging ? hostChargeSecondary || WeaponId == JediWeaponId.Disruptor : secondary;
		hostCharging = false;
		TryFire( ray, actualSecondary, seconds );
	}

	/// <summary>Host entry point for NPCs, scripted weapons and native regression tests.</summary>
	public virtual bool TryFire( Ray ray, bool secondary = false, float chargedSeconds = 0 )
	{
		if ( !Networking.IsHost || hostNextFire > 0 || !ray.Position.IsFinite || !ray.Forward.IsFinite || ray.Forward.Length < .9f || !float.IsFinite( chargedSeconds ) )
			return false;
		if ( IsHeld && !IsActive )
			return false;
		chargedSeconds = Math.Clamp( chargedSeconds, 0, 3 );
		var d = Definition;
		ray = new Ray( ray.Position, ray.Forward.Normal );
		int cost = d.Cost( secondary, chargedSeconds );
		if ( UsesAmmo )
		{
			int available = GetReserveAmmo( PrimaryAmmoType );
			int baseCost = secondary ? d.SecondaryCost : d.PrimaryCost;
			if ( available < baseCost )
				return false;
			int interval = secondary ? d.AltChargeInterval : d.ChargeInterval;
			int stepCost = secondary ? d.AltChargeCost : d.ChargeCost;
			if ( interval > 0 && stepCost > 0 && cost > available )
			{
				// The original stops charging when it cannot pay the next interval.
				chargedSeconds = Math.Min( chargedSeconds, ((available - baseCost) / stepCost + 1) * interval / 1000f - .001f );
				cost = d.Cost( secondary, chargedSeconds );
			}
		}
		void CommitShot()
		{
			if ( UsesAmmo )
				TakePrimaryAmmo( cost );
			hostNextFire = (secondary ? d.SecondaryMilliseconds : d.PrimaryMilliseconds) / 1000f;
		}
		if ( secondary && WeaponId == JediWeaponId.DetPack )
		{
			CommitShot();
			foreach ( var pack in Scene.GetAllComponents<JediProjectile>().Where( p => p.WeaponId == WeaponId && p.Attacker == Attacker ).ToArray() )
				pack.Detonate();
		}
		else
		{
			var plan = JediShotPlan.Build( WeaponId, secondary, chargedSeconds );
			ray = ResolveLaunchRay( ray, plan.Length == 0 ? 0 : plan.Max( s => s.Radius ) );
			var shots = new (Ray Aim, JediShot Shot)[plan.Length];
			for ( int i = 0; i < plan.Length; i++ )
			{
				var shot = plan[i];
				if ( WeaponId == JediWeaponId.Bowcaster && !secondary )
					shot = shot with
					{
						Speed = shot.Speed * Game.Random.Float( .7f, 1.3f )
					};
				if ( WeaponId == JediWeaponId.Flechette && secondary )
					shot = shot with
					{
						Speed = Game.Random.Float( 700, 1400 ),
						Lifetime = Game.Random.Float( 1.5f, 3.5f )
					};
				if ( WeaponId == JediWeaponId.Flechette && !secondary )
					shot = shot with
					{
						Bounces = Game.Random.Int( 5, 8 )
					};
				float pitch = Game.Random.Float( -shot.Spread, shot.Spread );
				float yaw = shot.Yaw + (WeaponId == JediWeaponId.Bowcaster && !secondary ? 0 : Game.Random.Float( -shot.Spread, shot.Spread ));
				if ( WeaponId == JediWeaponId.Flechette && secondary )
				{
					pitch = -Game.Random.Float( 8, 12 );
					yaw = Game.Random.Float( -2, 2 );
				}
				var rotation = Rotation.LookAt( ray.Forward ) * Rotation.From( pitch, yaw, 0 );
				var aim = new Ray( ray.Position, rotation.Forward );
				if ( Holder is JediNpc npc && WouldHitProtectedActor( npc, aim, shot ) )
					return false;
				shots[i] = (aim, shot);
			}
			CommitShot();
			foreach ( var (aim, shot) in shots )
			{
				if ( shot.Kind is JediShotKind.Hitscan or JediShotKind.Melee or JediShotKind.Shockwave )
					FireRay( aim, shot, secondary );
				else
					SpawnProjectile( aim, shot, secondary );
			}
		}
		PresentShot( secondary );
		JediBotAwareness.ReportShot( Attacker );
		return true;
	}

	private bool WouldHitProtectedActor( JediNpc npc, Ray aim, JediShot shot )
	{
		var trace = Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * shot.Range )
			.Radius( Math.Max( shot.Radius, 3 ) ).UseHitboxes()
			.IgnoreGameObjectHierarchy( npc.GameObject ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "viewmodel", "jedi_projectile" );
		for ( int i = 0; i < shot.Penetrations; i++ )
		{
			var hit = trace.Run();
			if ( !hit.Hit )
				break;
			var actor = hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject
				?? hit.GameObject?.GetComponentInParent<PlayerController>()?.GameObject;
			if ( npc.ShouldAvoidShooting( actor ) )
				return true;
			if ( shot.SplashRadius > 0 && Scene.GetAllComponents<Component.IDamageable>().OfType<Component>().Any( victim =>
				victim.WorldPosition.DistanceSquared( hit.EndPosition ) < shot.SplashRadius * shot.SplashRadius &&
				npc.ShouldAvoidShooting( victim.GameObject ) ) )
				return true;
			if ( hit.GameObject?.GetComponentInParent<Component.IDamageable>() is not Component damageable )
				break;
			trace = trace.IgnoreGameObjectHierarchy( damageable.GameObject );
		}
		return false;
	}

	private void FireRay( Ray ray, JediShot shot, bool secondary )
	{
		if ( shot.Kind == JediShotKind.Melee )
			ray = new Ray( ray.Position + ray.Forward * 20 + Rotation.LookAt( ray.Forward ).Right * 4 - Vector3.Up * 6, ray.Forward );
		var trace = Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward * shot.Range ).Radius( shot.Radius ).UseHitboxes().IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "viewmodel", "jedi_projectile" );
		Vector3 start = ray.Position;
		for ( int i = 0; i < shot.Penetrations; i++ )
		{
			var hit = trace.Run();
			if ( shot.Kind == JediShotKind.Shockwave )
				SpawnProjectile( new Ray( hit.EndPosition, ray.Forward ), shot, secondary );
			else
				BaseCombatWeapon.ShootBullet( hit, shot.Damage, shot.Damage * 4, Attacker, GameObject, new TagSet { "jedi", "energy" }, false );
			PresentRay( start, hit.EndPosition, hit.Normal, hit.Hit, secondary, hit.GameObject?.GetComponentInParent<PlayerController>() != null );
			if ( !hit.Hit || !hit.GameObject.IsValid() || hit.GameObject.GetComponentInParent<IDamageable>() is not Component victim )
				break;
			trace = trace.IgnoreGameObjectHierarchy( victim.GameObject );
		}
	}

	private void SpawnProjectile( Ray ray, JediShot shot, bool secondary )
	{
		using var scope = Scene.Push();
		if ( WeaponId is JediWeaponId.DetPack or JediWeaponId.TripMine )
		{
			var existing = Scene.GetAllComponents<JediProjectile>().Where( p => p.WeaponId == WeaponId && p.Attacker == Attacker ).OrderByDescending( p => p.Age ).ToArray();
			foreach ( var old in existing.Take( Math.Max( 0, existing.Length - 9 ) ) )
				old.GameObject.Destroy();
		}
		var go = new GameObject( false, Definition.Title + " projectile" );
		go.NetworkMode = NetworkMode.Object;
		go.WorldPosition = ray.Position;
		go.WorldRotation = Rotation.LookAt( ray.Forward );
		go.Tags.Add( "jedi_projectile" );
		var projectile = go.AddComponent<JediProjectile>();
		projectile.WeaponId = WeaponId;
		projectile.LaunchPosition = ray.Position;
		projectile.Shot = shot;
		projectile.Shockwave = shot.Kind == JediShotKind.Shockwave;
		projectile.Alternate = secondary;
		projectile.Attacker = Attacker;
		projectile.Weapon = GameObject;
		projectile.Velocity = ray.Forward * shot.Speed + Vector3.Up * shot.UpBoost;
		// Lock state is acquired and checked on the host, never accepted as a client target claim.
		if ( WeaponId == JediWeaponId.RocketLauncher && shot.Speed < 900 && lockedTarget.IsValid() && lockAge >= .75f )
			projectile.HomingTarget = lockedTarget;
		string modelPath = WeaponId switch
		{
			JediWeaponId.RocketLauncher => "merr_sonn/projectile.md3",
			JediWeaponId.Thermal => "thermal/thermal_proj.md3",
			JediWeaponId.TripMine => "laser_trap/laser_trap_w.glm",
			JediWeaponId.DetPack => "detpack/det_pack_proj.glm",
			_ => null
		};
		if ( modelPath != null )
			go.AddComponent<ModelRenderer>().Model = Model.Load( "mount://jediacademy/models/weapons2/" + modelPath + ".vmdl" );
		if ( WeaponId is JediWeaponId.TripMine or JediWeaponId.DetPack )
		{
			go.Tags.Remove( "jedi_projectile" );
			go.AddComponent<BoxCollider>().Scale = new Vector3( Math.Max( 4, shot.Radius * 2 ) );
		}
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PresentShot( bool secondary )
	{
		fireAnimationAge = 0;
		StopChargeSound();
		string name = secondary ? "alt_fire.wav" : "fire.wav";
		if ( WeaponId == JediWeaponId.Demp2 && secondary )
			name = "altfire.wav";
		if ( WeaponId is JediWeaponId.Bowcaster or JediWeaponId.StunBaton or JediWeaponId.Thermal or JediWeaponId.DetPack or JediWeaponId.TripMine )
			name = WeaponId == JediWeaponId.StunBaton ? "fire.mp3" : "fire.wav";
		JediWeaponEffects.Sound( $"sound/weapons/{Definition.SoundDirectory}/{name}", WorldPosition );
		PostWeaponEvent( WeaponEvents.Attack );
		WeaponModel?.OnAttack();
		var muzzle = PresentationMuzzle();
		JediEffectPlayer.Play( Scene, JediWeaponPresentation.Muzzle( WeaponId, secondary ), muzzle.Position, muzzle.Rotation.Forward );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PresentRay( Vector3 start, Vector3 end, Vector3 normal, bool hit, bool secondary, bool flesh )
	{
		// The host already resolved cover and the launch origin; preserve it for beam effects.
		if ( WeaponId is JediWeaponId.Disruptor or JediWeaponId.Concussion )
			JediWeaponPresentation.Beam( Scene, WeaponId, start, end, secondary );
		if ( hit && WeaponId != JediWeaponId.Demp2 )
			JediWeaponEffects.Impact( Scene, end, WeaponId, 0, normal, secondary, flesh );
	}

	protected override void OnHolstered()
	{
		charging = false;
		zoomed = false;
		chargeSound?.Stop();
		chargeSound = null;
		CancelCharge();
		base.OnHolstered();
	}
	[Rpc.Host( NetFlags.OwnerOnly )]
	private void CancelCharge()
	{
		hostCharging = false;
		StopChargeSound();
	}
	private SoundHandle chargeSound;
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PresentCharge()
	{
		StopChargeSound();
		string name = WeaponId == JediWeaponId.Thermal ? "charge.wav" : "altcharge.wav";
		if ( WeaponId != JediWeaponId.RocketLauncher )
			chargeSound = JediWeaponEffects.Sound( $"sound/weapons/{Definition.SoundDirectory}/{name}", PresentationMuzzle().Position );
	}
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void StopChargeSound()
	{
		chargeSound?.Stop();
		chargeSound = null;
	}
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( zoomed )
			view.FieldOfView = 25;
	}
}

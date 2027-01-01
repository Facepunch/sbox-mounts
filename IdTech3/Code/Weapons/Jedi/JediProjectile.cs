namespace IdTech3.jedi;

/// <summary>Host-simulated swept projectiles; clients only render the replicated motion.</summary>
public sealed class JediProjectile : Component, Component.IDamageable
{
	[Property, Sync]
	public Vector3 LaunchPosition
	{
		get; set;
	}
	private GameObject boltVisual;
	private PointLight boltLight;
	private SoundHandle flightSound;
	private bool warningSent;
	private float lastBounceSound = -1;
	protected override void OnEnabled()
	{
		if ( WeaponId == JediWeaponId.Thermal )
			flightSound = JediWeaponEffects.Sound( "sound/weapons/thermal/thermloop.wav", WorldPosition, true );
	}
	protected override void OnDisabled()
	{
		flightSound?.Stop();
		flightSound = null;
		if ( boltVisual.IsValid() )
			boltVisual.Destroy();
		boltVisual = null;
		if ( boltLight.IsValid() )
			boltLight.GameObject.Destroy();
		boltLight = null;
	}

	[Property, Sync]
	public JediWeaponId WeaponId
	{
		get; set;
	}
	[Property, Sync]
	public Vector3 Velocity
	{
		get; set;
	}
	[Property, Sync]
	public bool Stuck
	{
		get; set;
	}
	public JediShot Shot
	{
		get; set;
	}
	public GameObject Attacker
	{
		get; set;
	}
	public GameObject Weapon
	{
		get; set;
	}
	public GameObject HomingTarget
	{
		get; set;
	}
	public float Age
	{
		get; private set;
	}
	public bool Finished
	{
		get; private set;
	}
	private float stuckAge;
	private SceneTraceResult attachedHit;
	[Property, Sync] public float Health { get; set; } = 5;
	[Property, Sync]
	public Vector3 SurfaceNormal
	{
		get; set;
	}
	[Property, Sync]
	public bool Laser
	{
		get; set;
	}
	[Property, Sync]
	public bool Alternate
	{
		get; set;
	}
	private TimeUntil nextVisual;
	[Property, Sync]
	public bool Armed
	{
		get; set;
	}
	private bool shockStarted;
	private ModelRenderer shell;
	private Vector3 impactNormal = Vector3.Up;
	private int remainingBounces;
	private bool initialized;
	private float lastSaberDeflect = -1;
	private readonly HashSet<IDamageable> shockHits = new();
	[Property, Sync]
	public bool Shockwave
	{
		get; set;
	}
	[Property, Sync]
	public float ShockRadius
	{
		get; set;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost )
			Simulate( Time.Delta );
	}

	/// <summary>Also used by the engine regression test to advance real traces deterministically.</summary>
	public void Simulate( float delta )
	{
		if ( !Networking.IsHost || Shot == null || Finished || !float.IsFinite( delta ) || delta <= 0 )
			return;
		if ( !initialized )
		{
			remainingBounces = Shot.Bounces;
			initialized = true;
		}
		int steps = Math.Max( 1, (int)Math.Ceiling( Math.Min( delta, 1 ) * 120 ) );
		float dt = Math.Min( delta, 1 ) / steps;
		for ( int i = 0; i < steps && !Finished; i++ )
			Step( dt );
	}

	private SceneTrace Trace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to )
		.Size( new Vector3( Shot.Radius * 2 ) ).UseHitboxes()
		.IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( Weapon ).IgnoreGameObjectHierarchy( GameObject )
		.WithoutTags( "trigger", "viewmodel", "jedi_projectile" );

	private void Step( float dt )
	{
		Age += dt;
		if ( WeaponId == JediWeaponId.Thermal && !warningSent && Age >= 3 )
		{
			warningSent = true;
			PresentSound( "sound/weapons/thermal/warning.wav" );
		}
		if ( Shot.Kind == JediShotKind.Shockwave )
		{
			float fraction = Math.Min( Age / .8f, 1 );
			ShockRadius = Shot.SplashRadius * fraction * fraction * fraction;
			JediWeaponDamage.Radial( Scene, WorldPosition, ShockRadius, Shot.Damage, Attacker, Weapon, shock: true, damaged: shockHits );
			if ( fraction >= 1 )
			{
				Finished = true;
				GameObject.Destroy();
			}
			return;
		}
		if ( Age >= Shot.Lifetime )
		{
			Detonate();
			return;
		}
		if ( Stuck )
		{
			if ( Age - stuckAge < (Shot.Kind == JediShotKind.TripLaser ? 1 : 2) )
				return;
			Armed = true;
			if ( Shot.Kind == JediShotKind.TripLaser )
			{
				var ray = TraceTripLaser( out _, out _ );
				if ( ray.StartedSolid || ray.GameObject?.GetComponentInParent<PlayerController>() != null )
					Detonate();
			}
			else if ( Shot.Kind == JediShotKind.TripProximity )
			{
				if ( Age - stuckAge >= 30 )
				{
					Detonate();
					return;
				}
				foreach ( var target in Scene.GetAllComponents<PlayerController>() )
				{
					if ( target.GameObject == Attacker || target.WorldPosition.Distance( WorldPosition ) >= 128 )
						continue;
					Detonate();
					break;
				}
			}
			return;
		}
		if ( HomingTarget.IsValid() )
		{
			var desired = (HomingTarget.WorldPosition - WorldPosition).Normal;
			Velocity = Vector3.Lerp( Velocity.Normal, desired, Math.Min( dt * 5, 1 ) ).Normal * Shot.Speed;
		}
		var next = WorldPosition + Velocity * dt + Vector3.Down * (Shot.Gravity * dt * dt * .5f);
		Velocity += Vector3.Down * (Shot.Gravity * dt);
		if ( Shot.Kind == JediShotKind.Bolt && Shot.SplashDamage == 0 && Age - lastSaberDeflect > .1f )
			foreach ( var saber in Scene.GetAllComponents<JediSaberWeapon>() )
				if ( saber.TryDeflect( this, WorldPosition, next ) )
				{
					lastSaberDeflect = Age;
					return;
				}
		bool sticks = Shot.Kind is JediShotKind.TripLaser or JediShotKind.TripProximity or JediShotKind.DetPack;
		var trace = Trace( WorldPosition, next );
		var hit = (sticks ? trace.UseHitPosition( true ) : trace).Run();
		if ( !hit.Hit && !hit.StartedSolid )
		{
			WorldPosition = next;
			return;
		}
		// NPCs can react to a frontal bolt that reached their body between blade samples.
		var npc = hit.GameObject?.GetComponentInParent<JediNpc>();
		if ( Age - lastSaberDeflect > .1f && npc?.Weapon is JediSaberWeapon guard &&
			guard.TryDeflect( this, WorldPosition, hit.EndPosition, npcBodyContact: true ) )
		{
			lastSaberDeflect = Age;
			return;
		}
		WorldPosition = hit.EndPosition;
		impactNormal = hit.Normal;
		var victim = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<IDamageable>() : null;
		if ( sticks )
		{
			Stuck = true;
			stuckAge = Age;
			Velocity = 0;
			Laser = Shot.Kind == JediShotKind.TripLaser;
			attachedHit = hit;
			PresentSound( WeaponId == JediWeaponId.DetPack ? "sound/weapons/detpack/stick.wav" : "sound/weapons/laser_trap/stick.wav" );
			SurfaceNormal = hit.Normal.Length > .5f ? hit.Normal.Normal : Vector3.Up;
			var up = MathF.Abs( SurfaceNormal.z ) > .98f ? Vector3.Forward : Vector3.Up;
			// Both imported models have their mounting face at X = 0 and point along +X.
			WorldRotation = Rotation.LookAt( SurfaceNormal, up );
			WorldPosition = (hit.Hit && !hit.StartedSolid ? hit.HitPosition : hit.EndPosition) + SurfaceNormal * .1f;
			if ( hit.GameObject.IsValid() )
				GameObject.SetParent( hit.GameObject, true );
			return;
		}
		if ( victim == null && (remainingBounces > 0 || remainingBounces == -1) )
		{
			if ( WeaponId == JediWeaponId.Thermal && Age - lastBounceSound >= .1f && Velocity.Length > 40 )
			{
				lastBounceSound = Age;
				PresentSound( $"sound/weapons/thermal/bounce{Game.Random.Int( 1, 2 )}.wav" );
			}
			Velocity = (Velocity - 2 * Velocity.Dot( hit.Normal ) * hit.Normal) * Shot.Restitution;
			if ( remainingBounces > 0 )
				remainingBounces--;
			WorldPosition += hit.Normal * .1f;
			if ( WeaponId == JediWeaponId.Flechette && Shot.SplashDamage == 0 )
				Shot = Shot with
				{
					Gravity = 800
				};
			if ( Shot.Gravity > 0 && hit.Normal.z > .7f && Velocity.Length < 40 )
			{
				Velocity = 0;
				// Resting grenades retain their fuse, but are not armed mines.
				Shot = Shot with
				{
					Gravity = 0
				};
			}
			return;
		}
		if ( victim != null && Shot.Damage > 0 )
			BaseCombatWeapon.ShootBullet( hit, Shot.Damage, Shot.Damage * 2, Attacker, Weapon, new TagSet { "jedi", "energy" }, false );
		Detonate( hit.GameObject );
	}

	private SceneTraceResult TraceTripLaser( out Vector3 emitter, out Vector3 direction )
	{
		direction = WorldRotation.Forward;
		emitter = WorldPosition + direction * 6.5f;
		return Scene.Trace.Ray( emitter, emitter + direction * 1024 ).UseHitboxes()
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "viewmodel", "jedi_projectile" ).Run();
	}

	public void Detonate( GameObject directHit = null )
	{
		if ( !Networking.IsHost || Finished || Shot == null )
			return;
		Finished = true;
		flightSound?.Stop();
		flightSound = null;
		if ( WeaponId == JediWeaponId.DetPack && Stuck && attachedHit.GameObject.IsValid() )
			BaseCombatWeapon.ShootBullet( attachedHit, Shot.Damage, Shot.Damage * 2, Attacker, Weapon, new TagSet { "jedi", "explosion" }, false );
		if ( Shot.SplashDamage > 0 )
			JediWeaponDamage.Radial( Scene, WorldPosition, Shot.SplashRadius, Shot.SplashDamage, Attacker, Weapon, directHit );
		ShowImpact( WorldPosition, Shot.SplashRadius, impactNormal, directHit?.GetComponentInParent<PlayerController>() != null );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowImpact( Vector3 position, float radius, Vector3 normal, bool flesh )
	{
		JediWeaponEffects.Impact( Scene, position, WeaponId, radius, normal, Alternate, flesh );
		string sound = WeaponId switch
		{
			JediWeaponId.Thermal => "thermal/explode.wav",
			JediWeaponId.TripMine or JediWeaponId.DetPack or JediWeaponId.Flechette => "detpack/explode.wav",
			JediWeaponId.Concussion => "concussion/explosion.wav",
			JediWeaponId.Repeater when radius > 0 => "repeater/alt_explode.wav",
			JediWeaponId.Demp2 => "demp2/hitwall.wav",
			_ => JediWeapons.Get( WeaponId ).SoundDirectory + "/hit_wall.wav"
		};
		JediWeaponEffects.Sound( "sound/weapons/" + sound, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PresentSound( string sample ) => JediWeaponEffects.Sound( sample, WorldPosition );

	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( !Networking.IsHost || Finished || Shot?.Kind is not (JediShotKind.DetPack or JediShotKind.TripLaser or JediShotKind.TripProximity) || info.Damage <= 0 )
			return;
		Health -= info.Damage;
		if ( WeaponId == JediWeaponId.DetPack || Health <= 0 )
			Detonate();
	}

	private void UpdateBoltLight()
	{
		bool active = !Finished && !Stuck && Velocity.Length > 1 && WeaponId is JediWeaponId.Blaster or JediWeaponId.BlasterPistol or JediWeaponId.Bryar;
		if ( !active )
		{
			if ( boltLight.IsValid() )
				boltLight.Enabled = false;
			return;
		}
		if ( !boltLight.IsValid() )
		{
			var child = new GameObject( GameObject, true, "Blaster projectile light" );
			child.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			boltLight = child.AddComponent<PointLight>();
			boltLight.Radius = 160;
			boltLight.Attenuation = 50;
			boltLight.Shadows = true;
			//boltLight.LightColor = new Color(1,.08f,.025f)*4;
		}
		boltLight.Enabled = true;
		boltLight.LocalPosition = new Vector3( -37f, 0, 0 );
		if ( WeaponId == JediWeaponId.Blaster )
			boltLight.LightColor = new Color( 1, .08f, .025f ) * 4;
		else
			boltLight.LightColor = new Color( 1, .5f, .25f ) * 4;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;
		if ( flightSound != null )
			flightSound.Position = WorldPosition;
		UpdateBoltLight();
		if ( WeaponId == JediWeaponId.RocketLauncher && Velocity.Length > 1 )
			WorldRotation = Rotation.LookAt( Velocity.Normal );
		if ( !Stuck && Velocity.Length > 1 && (WeaponId is JediWeaponId.Blaster or JediWeaponId.BlasterPistol or JediWeaponId.Bryar or JediWeaponId.Bowcaster or JediWeaponId.Demp2 || WeaponId == JediWeaponId.Repeater && !Alternate) )
		{
			if ( !boltVisual.IsValid() )
			{
				boltVisual = JediEffectPlayer.Play( Scene, JediWeaponPresentation.Projectile( WeaponId, Alternate ), WorldPosition, Velocity.Normal );
				if ( boltVisual.IsValid() )
				{
					boltVisual.GetComponent<JediWeaponEffectLifetime>().Enabled = false;
					boltVisual.SetParent( GameObject, true );
					foreach ( var primitive in boltVisual.GetComponentsInChildren<JediEffectPrimitive>() )
					{
						primitive.Projectile = this;
						primitive.FollowProjectile();
					}
				}
			}
			return;
		}
		if ( Shockwave )
		{
			if ( !shockStarted )
			{
				shockStarted = true;
				JediEffectPlayer.Play( Scene, "demp2/altdetonate", WorldPosition, Vector3.Up );
				var go = new GameObject( GameObject, true, "DEMP2 shell" );
				go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				shell = go.AddComponent<ModelRenderer>();
				shell.Model = Model.Load( "mount://jediacademy/models/items/sphere.md3.vmdl" );
				if ( Sandbox.Mounting.Directory.Get( "jediacademy" ) is JediAcademyMount mount )
					shell.MaterialOverride = mount.LoadMaterial( "gfx/effects/demp2shell" );
			}
			if ( shell.IsValid() && shell.Model is { IsError: false } )
			{
				float baseRadius = Math.Max( shell.Model.Bounds.Size.x * .5f, 1 );
				shell.GameObject.LocalScale = new Vector3( Math.Max( ShockRadius / baseRadius, .01f ) );
				shell.Tint = Color.White.WithAlpha( .6f );
			}
			return;
		}
		if ( nextVisual > 0 )
			return;
		nextVisual = 1f / 60f;
		if ( Stuck )
		{
			if ( Laser && Armed )
			{
				var hit = TraceTripLaser( out var emitter, out var direction );
				JediEffectPlayer.Play( Scene, "tripMine/laserMP", emitter, direction, hit.EndPosition );
			}
			return;
		}
		if ( Velocity.Length > 1 )
			JediEffectPlayer.Play( Scene, JediWeaponPresentation.Projectile( WeaponId, Alternate ), WorldPosition, Velocity.Normal );
	}

}

internal static class JediWeaponDamage
{
	public static void Radial( Scene scene, Vector3 origin, float radius, float damage, GameObject attacker, GameObject weapon, GameObject ignore = null, bool shock = false, HashSet<Component.IDamageable> damaged = null )
	{
		if ( !Networking.IsHost || radius <= 0 )
			return;
		foreach ( var component in scene.GetAllComponents<Component.IDamageable>().OfType<Component>().ToArray() )
		{
			if ( !component.IsValid() || component.GameObject == ignore || damaged?.Contains( (Component.IDamageable)component ) == true )
				continue;
			var target = component.GameObject;
			var center = target.WorldPosition;
			var collider = target.GetComponentInChildren<Collider>();
			var bounds = collider != null ? collider.LocalBounds.Transform( collider.WorldTransform ) : new BBox( center - 1, center + 1 );
			var closest = bounds.ClosestPoint( origin );
			var offset = closest - origin;
			if ( shock )
				offset.z *= .5f;
			float distance = offset.Length;
			if ( distance >= radius )
				continue;
			var visible = scene.Trace.Ray( origin, bounds.Center ).IgnoreGameObjectHierarchy( weapon ).WithoutTags( "jedi_projectile", "trigger" ).Run();
			if ( !shock && visible.Hit && visible.GameObject.GetComponentInParent<Component.IDamageable>() != component as Component.IDamageable )
				continue;
			float amount = shock ? damage : damage * (1 - distance / radius);
			if ( target == attacker && !shock )
				amount *= .5f;
			var info = new DamageInfo { Damage = amount, Attacker = attacker, Weapon = weapon, Origin = origin, Position = closest, Tags = new TagSet { "jedi", shock ? "shock" : "explosion" } };
			((Component.IDamageable)component).OnDamage( info );
			damaged?.Add( (Component.IDamageable)component );
		}
	}
}

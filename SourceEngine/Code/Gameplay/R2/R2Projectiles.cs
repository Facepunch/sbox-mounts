using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 pilot projectile (EPG, SMR, Softball, Cold War, MGL, Archer, Thunderbolt). Every peer simulates it locally like
/// <see cref="Bolt"/>, but only the shooter's copy deals damage: direct hits go through the weapon's bullet claim and explosions
/// are reported to the host for authoritative area damage. A projectile never creates a networked GameObject.
/// </summary>
[Title( "Titanfall Projectile" )]
[Category( "Titanfall 2" )]
public sealed class R2Projectile : Component
{
	/// <summary>Titanfall's sv_gravity.</summary>
	const float WorldGravity = 750f;
	internal const float StickyFuseSeconds = 1.4f;
	const float MagneticRange = 260f;
	internal const float ArcZapRadius = 220f;
	const float ArcZapInterval = 0.18f;
	const float HomingSearchRange = 5000f;
	const float HomingTargetCosine = 0.7f;
	const float HomingTurnRate = 5.5f;
	const float TrailLength = 160f;
	const float BarrelBlend = 400f;

	[Property] public Firearm Weapon { get; set; }
	[Property] public bool Shooter { get; set; } = true;
	internal WeaponProjectileBehavior Behavior { get; set; }
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float GravityScale { get; set; }
	[Property] public float Lifetime { get; set; } = 6f;
	[Property] public float Radius { get; set; } = 2f;
	[Property] public Vector3 Muzzle { get; set; }
	[Property] public Color Tint { get; set; } = Color.White;
	[Property] public GameObject HomingTarget { get; set; }
	[Property] public string Trail { get; set; }
	[Property] public string ModelPath { get; set; }
	[Property] public string FlightSound { get; set; }
	internal ProjectileDamageSnapshot DamageSnapshot { get; set; }

	float _age;
	float _travelled;
	float _nextZap;
	float _fuse;
	bool _finished;
	bool _stuck;
	GameObject _stuckTo;
	Transform _stuckLocal;
	Vector3 _stuckWorld;
	Vector3 _stuckNormal = Vector3.Up;
	Vector3 _stuckLocalNormal;
	Surface _stuckSurface;
	GameObject _effect;
	GameObject _visual;
	LineRenderer _trail;
	Vector3 _barrel;
	MilesPlayer.Voices _flightSound;

	internal Guid LaunchId { get; set; }

	Vector3 CurrentVisualPosition() => _stuck ? WorldPosition : WorldPosition + _barrel * MathF.Max( 0, 1 - _travelled / BarrelBlend );

	protected override void OnStart()
	{
		if ( Velocity.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( Velocity );
		if ( Behavior == WeaponProjectileBehavior.StickyGrenade ) _fuse = StickyFuseSeconds;
		if ( Application.IsDedicatedServer ) return;
		var barrelDelta = Muzzle.IsFinite ? Muzzle - WorldPosition : Vector3.Zero;
		_barrel = barrelDelta.LengthSquared <= 96f * 96f ? barrelDelta : Vector3.Zero;
		if ( !string.IsNullOrEmpty( FlightSound ) )
			_flightSound = MilesPlayer.Play( FlightSound, GameObject, world: true );
		if ( !string.IsNullOrEmpty( ModelPath ) )
			_ = LoadProjectileModelAsync( ModelPath );
		if ( MountedEffects.Prefab( Trail, "r2" ) is { } effect )
		{
			var localBarrel = WorldRotation.Inverse * _barrel;
			_effect = effect.Clone( new CloneConfig { Parent = GameObject, Transform = new Transform( localBarrel ), StartEnabled = false } );
			_effect.NetworkMode = NetworkMode.Never;
			_effect.WorldPosition = WorldPosition + _barrel;
			_effect.WorldRotation = WorldRotation;
			_effect.Enabled = true;
			return;
		}
		if ( !string.IsNullOrEmpty( ModelPath ) ) return;
		_trail = AddComponent<LineRenderer>();
		_trail.UseVectorPoints = true;
		_trail.VectorPoints = [WorldPosition + _barrel, WorldPosition];
		_trail.Color = Tint;
		_trail.Width = 2f;
		_trail.Opaque = false;
		_trail.Additive = true;
		_trail.CastShadows = false;
		_trail.Lighting = false;
	}

	async Task LoadProjectileModelAsync( string modelPath )
	{
		try
		{
			var model = await ModelLoader.LoadAsync( $"mount://r2/{modelPath}.vmdl" );
			if ( !IsValid || _finished || model is not { IsError: false } ) return;
			var visual = new GameObject( GameObject, false, "Projectile Visual" ) { NetworkMode = NetworkMode.Never };
			visual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			// Mounted R2 projectile MDLs (projectile_arl, projectile_rocket_launcher_sram, mgl_grenade) are nose-forward along +X.
			visual.WorldPosition = CurrentVisualPosition();
			visual.LocalRotation = Rotation.Identity;
			var renderer = visual.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			_visual = visual;
			visual.Enabled = true;
		}
		catch ( Exception e )
		{
			Log.Trace( $"Couldn't load projectile model '{modelPath}': {e.Message}" );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Weapon.IsValid() || _finished || !float.IsFinite( Velocity.x + Velocity.y + Velocity.z ) )
		{
			GameObject.Destroy();
			return;
		}
		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		_age += dt;
		if ( _stuck )
		{
			if ( _stuckTo.IsValid() )
			{
				WorldTransform = _stuckTo.WorldTransform.ToWorld( _stuckLocal );
				_stuckNormal = _stuckTo.WorldRotation * _stuckLocalNormal;
				_stuckWorld = WorldPosition;
			}
			else WorldPosition = _stuckWorld;
			_fuse -= dt;
			if ( _fuse <= 0 )
				Detonate( WorldPosition, _stuckNormal, _stuckSurface );
			return;
		}
		if ( _age > Lifetime )
		{
			if ( Behavior == WeaponProjectileBehavior.StickyGrenade ) Detonate( WorldPosition, Vector3.Up, null );
			else GameObject.Destroy();
			return;
		}
		Velocity += Vector3.Down * WorldGravity * GravityScale * dt;
		if ( Behavior == WeaponProjectileBehavior.MagneticAntiTitan ) SteerMagnetic( dt );
		else if ( Behavior == WeaponProjectileBehavior.HomingTitan ) SteerHoming( dt );
		var start = WorldPosition;
		var end = start + Velocity * dt;
		var hit = Weapon.TraceProjectile( start, end, Radius );
		if ( hit.Hit )
		{
			OnImpact( hit );
			return;
		}
		WorldPosition = end;
		_travelled += start.Distance( end );
		if ( Velocity.LengthSquared > 1 ) WorldRotation = Rotation.LookAt( Velocity );
		_nextZap -= dt;
		if ( Behavior == WeaponProjectileBehavior.ArcZap && _nextZap <= 0 )
		{
			_nextZap = ArcZapInterval;
			ZapNearby();
		}
	}

	void OnImpact( SceneTraceResult hit )
	{
		var distance = _travelled + hit.Distance;
		var normal = hit.Normal.LengthSquared > 0.5f ? hit.Normal.Normal : -Velocity.Normal;
		if ( Behavior == WeaponProjectileBehavior.StickyGrenade )
		{
			Weapon.ProjectileHit( hit, distance, Shooter, DamageSnapshot, playImpactFx: true );
			_stuck = true;
			_stuckTo = hit.GameObject;
			_stuckNormal = normal;
			_stuckSurface = hit.Surface;
			_fuse = StickyFuseSeconds;
			WorldPosition = hit.EndPosition + normal * 1.5f;
			_stuckWorld = WorldPosition;
			if ( _stuckTo.IsValid() )
			{
				_stuckLocal = _stuckTo.WorldTransform.ToLocal( WorldTransform );
				_stuckLocalNormal = _stuckTo.WorldRotation.Inverse * normal;
			}
			Velocity = Vector3.Zero;
			return;
		}
		Weapon.ProjectileHit( hit, distance, Shooter, DamageSnapshot, playImpactFx: false );
		Detonate( hit.EndPosition, normal, hit.Surface, hit.GameObject?.Root );
	}

	void Detonate( Vector3 origin, Vector3 normal, Surface surface, GameObject directHitRoot = null )
	{
		if ( _finished ) return;
		_finished = true;
		if ( Shooter )
			Weapon.ProjectileBlast( LaunchId, origin, normal, directHitRoot );
		if ( !Application.IsDedicatedServer )
			Weapon.ProjectileExplosionFx( origin, normal, surface );
		GameObject.Destroy();
	}

	static Vector3 SteerDirection( Vector3 forward, Vector3 desired, float t )
	{
		if ( desired.LengthSquared < 0.0001f ) return forward;
		var rot = Rotation.FromToRotation( forward, desired.Normal );
		var steered = Rotation.Slerp( Rotation.Identity, rot, Math.Clamp( t, 0f, 1f ) ) * forward;
		return steered.LengthSquared > 0.0001f ? steered.Normal : forward;
	}

	void SteerMagnetic( float dt )
	{
		var speed = Velocity.Length;
		if ( speed < 1 ) return;
		if ( FindHeavy( MagneticRange, Vector3.Zero, 0, out _, out var center ) )
			Velocity = SteerDirection( Velocity / speed, center - WorldPosition, dt * 10f ) * speed;
	}

	void SteerHoming( float dt )
	{
		var speed = Velocity.Length;
		if ( speed < 1 ) return;
		var forward = Velocity / speed;
		GameObject target = null;
		if ( HomingTarget is { } designated && designated.IsValid() ) target = designated;
		else if ( FindHeavy( HomingSearchRange, forward, HomingTargetCosine, out var found, out _ ) ) target = found;
		if ( target is null ) return;
		Velocity = SteerDirection( forward, TargetCenter( target ) - WorldPosition, dt * HomingTurnRate ) * speed;
	}

	bool FindHeavy( float range, Vector3 forward, float minimumCosine, out GameObject target, out Vector3 center )
	{
		GameObject bestTarget = null;
		var bestCenter = Vector3.Zero;
		var attacker = Weapon.ProjectileAttackerRoot;
		var bestDistance = range * range;
		foreach ( var titan in Scene.GetAllComponents<Titan>() )
			Consider( titan.GameObject );
		foreach ( var heavy in Scene.GetAllComponents<HeavyArmor>() )
			Consider( heavy.GameObject );
		target = bestTarget;
		center = bestCenter;
		return bestTarget is not null;

		void Consider( GameObject root )
		{
			if ( root is null || !root.IsValid() || root == attacker ) return;
			if ( root.GetComponent<BaseNpc>() is { Health: <= 0 } ) return;
			if ( !IsHostileTarget( root, attacker ) ) return;
			var at = TargetCenter( root );
			var to = at - WorldPosition;
			var distance = to.LengthSquared;
			if ( distance >= bestDistance || distance < 1 ) return;
			if ( minimumCosine > 0 && Vector3.Dot( forward, to.Normal ) < minimumCosine ) return;
			bestDistance = distance;
			bestTarget = root;
			bestCenter = at;
		}
	}

	internal static Vector3 TargetCenter( GameObject root )
	{
		var bounds = root.GetBounds();
		return bounds.Size.LengthSquared > 0.01f ? bounds.Center : root.WorldPosition + Vector3.Up * 60f;
	}

	void ZapNearby()
	{
		var origin = WorldPosition;
		var attacker = Weapon.ProjectileAttackerRoot;
		var seen = new HashSet<Component>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, ArcZapRadius ) ) )
		{
			var damageable = obj.GetComponentInParent<Component.IDamageable>();
			if ( damageable is null || (damageable as Component) is not { } victim || !victim.IsValid() || !seen.Add( victim ) ) continue;
			var root = victim.GameObject.Root;
			if ( root == attacker ) continue;
			if ( !IsHostileTarget( root, attacker ) ) continue;
			var center = TargetCenter( victim.GameObject );
			var sight = Scene.Trace.Ray( origin, center ).WithoutTags( "trigger", "projectile", "ragdoll" ).IgnoreGameObjectHierarchy( attacker ).Run();
			if ( sight.Hit && sight.GameObject?.Root != root
				&& (sight.GameObject?.Components.GetInAncestorsOrSelf<Component.IDamageable>() as Component)?.GameObject?.Root != root ) continue;
			var point = victim.GameObject.GetBounds().ClosestPoint( origin );
			SpawnZapLine( origin, point );
			if ( Shooter )
				Weapon.ProjectileZap( LaunchId, victim.GameObject, origin, point );
		}
	}

	internal static bool IsHostileTarget( GameObject root, GameObject attacker )
	{
		if ( root is null || !root.IsValid() || root == attacker ) return false;
		var attackerRoot = attacker.IsValid() ? attacker.Root : null;
		if ( attackerRoot is not null && root == attackerRoot ) return false;
		if ( root.GetComponent<Titan>() is { } titan )
		{
			if ( titan.PilotObject.IsValid() )
			{
				if ( attackerRoot is not null && titan.PilotObject.Root == attackerRoot ) return false;
				if ( attackerRoot?.GetComponent<PlayerController>() is not null && titan.PilotObject.GetComponent<PlayerController>() is not null ) return false;
			}
		}
		if ( root.GetComponent<TitanPilot>() is { TitanObject: { } piloted } && piloted.IsValid() )
		{
			if ( attackerRoot is not null && piloted.Root == attackerRoot ) return false;
			if ( piloted.GetComponent<BaseNpc>() is { } pilotedNpc && attackerRoot is not null
				&& pilotedNpc.GetDisposition( attackerRoot ) is not (Disposition.Hostile or Disposition.Fearful) ) return false;
		}
		if ( root.GetComponent<BaseNpc>() is not { } npc ) return true;
		return attackerRoot is not null && npc.GetDisposition( attackerRoot ) is Disposition.Hostile or Disposition.Fearful;
	}

	void SpawnZapLine( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer ) return;
		var go = new GameObject( true, "Titanfall arc" ) { NetworkMode = NetworkMode.Never };
		go.WorldPosition = from;
		var line = go.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [from, to];
		line.Color = new Color( 0.35f, 0.78f, 1f );
		line.Width = 2.5f;
		line.Opaque = false;
		line.Additive = true;
		line.CastShadows = false;
		line.Lighting = false;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.2f;
	}

	protected override void OnUpdate()
	{
		var visualPos = CurrentVisualPosition();
		if ( _effect.IsValid() ) _effect.WorldPosition = visualPos;
		if ( _visual.IsValid() ) _visual.WorldPosition = visualPos;
		if ( !_trail.IsValid() ) return;
		var head = WorldPosition;
		var tail = _travelled < TrailLength || Velocity.LengthSquared < 0.01f ? Muzzle : head - Velocity.Normal * TrailLength;
		_trail.VectorPoints = [tail, head];
	}

	protected override void OnDestroy()
	{
		_flightSound?.Stop();
		_flightSound = null;
		if ( !_effect.IsValid() ) return;
		foreach ( var effect in _effect.GetComponentsInChildren<ParticleEffect>( true ) )
			if ( effect.Lifetime.Evaluate( 0.5f, 0.5f ) > 600 )
				effect.Lifetime = 0.001f;
	}
}
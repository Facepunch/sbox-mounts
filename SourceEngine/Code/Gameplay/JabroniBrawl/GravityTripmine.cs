using System;

namespace Source1.JabroniBrawl;

public sealed class GravityTripmine : PlacedTripmine, Component.IDamageable.IEvents
{
	const float PullDuration = 6;
	const float PullRadius = 500;
	const float CaptureRadius = 40;
	const float PullInterval = 0.02f;
	const float ReleaseInterval = 0.2f;
	const float ReleaseSpeed = 3000;
	const float RagdollImpulse = 60000;

	protected override string SoundPrefix => "JB.Projectile.Tripmine_Gravity";
	protected override string BeamMaterial => "sprites/xbeam5";
	protected override Color BeamColor => new Color( 52 / 255f, 55 / 255f, 1 );
	protected override float TriggerDelay => 0;

	[Sync( SyncFlags.FromHost )] bool Pulling { get; set; }
	TimeUntil _phaseEnds;
	float _pullTime;
	GameObject _vortex;
	GameObject _capturingVictim;
	SkinnedModelRenderer _capturingPlayerRenderer;
	readonly Queue<Cargo> _cargo = new();

	record struct Cargo( GameObject Object, Projectile Projectile, PhysicsOwnership Ownership, float FlightAge, float Clearance, bool Temporary );

	internal static void Place( GameObject owner, SceneTraceResult surface )
		=> Place<GravityTripmine>( owner, surface, "models/weapons/w_gravmine_placed.mdl", 100, PullRadius );

	protected override void OnTripped()
	{
		Pulling = true;
		_phaseEnds = PullDuration;
	}

	protected override void OnTriggered()
	{
		if ( Pulling && _phaseEnds > 0 )
		{
			_pullTime += Time.Delta;
			while ( _pullTime >= PullInterval )
			{
				_pullTime -= PullInterval;
				PullNearby();
			}
			return;
		}

		if ( Pulling )
		{
			Pulling = false;
			PlaySound( "Destroy" );
		}

		if ( _phaseEnds > 0 ) return;
		while ( _cargo.TryDequeue( out var cargo ) )
		{
			if ( !cargo.Object.IsValid() ) continue;
			Release( cargo );
			PlaySound( "ReleaseObject" );
			_phaseEnds = ReleaseInterval;
			return;
		}
		GameObject.Destroy();
	}

	void PullNearby()
	{
		var origin = WorldPosition + WorldRotation.Up;
		var targets = new HashSet<GameObject>();
		foreach ( var hit in Scene.FindInPhysics( new Sphere( origin, PullRadius ) ) )
		{
			var controller = hit.GetComponentInParent<PlayerController>();
			var actor = controller?.GameObject ?? hit.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
			var body = controller?.Body ?? hit.GetComponentInParent<Rigidbody>();
			var target = actor ?? body?.GameObject;
			if ( !target.IsValid() || !targets.Add( target ) ) continue;
			Pull( target, body, target.GetComponent<Projectile>(), actor.IsValid(), origin );
		}

		foreach ( var projectile in Scene.GetAllComponents<Projectile>().ToArray() )
		{
			if ( projectile.IsValid() && targets.Add( projectile.GameObject ) )
				Pull( projectile.GameObject, projectile.GetComponent<Rigidbody>(), projectile, false, origin );
		}
	}

	void Pull( GameObject target, Rigidbody body, Projectile projectile, bool actor, Vector3 origin )
	{
		if ( target == GameObject || target == Support || !target.Active || projectile is PlacedTripmine or RadarSensor { Deployed: true } or SurfaceCharge { Attached: true } ) return;
		var health = actor ? Npcs.HealthOf( target ) : null;
		if ( actor && health is not { Health: > 0 } || !actor && !projectile.IsValid() && body is not { MotionEnabled: true } ) return;

		var bounds = body.IsValid() && body.PhysicsBody.IsValid() ? body.PhysicsBody.GetBounds() : target.GetBounds();
		var direction = (bounds.Center - origin).Normal;
		var point = bounds.ClosestPoint( origin + direction * 4 );
		var distance = point.Distance( origin );
		if ( distance >= PullRadius ) return;
		var obstruction = Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger" ).Run();
		if ( obstruction.Hit ) return;

		if ( distance <= CaptureRadius )
		{
			if ( health is not null )
			{
				_capturingVictim = target;
				var damage = new DamageInfo( Damage, Attacker, GameObject ) { Position = point, Origin = origin };
				damage.Tags.Add( "dissolve" );
				health.OnDamage( damage );
				_capturingVictim = null;
				_capturingPlayerRenderer = null;
			}
			else
			{
				Capture( target, body, projectile );
			}
			return;
		}

		var delta = -direction * (60 * (1 - MathF.Pow( distance / PullRadius, 0.4f )));
		if ( body is { MotionEnabled: true } )
		{
			if ( !body.IsProxy ) body.Velocity += delta;
			else if ( body.PhysicsBody.IsValid() )
				PropDamage.ApplyImpulseAt( body.GameObject, body.PhysicsBody.MassCenter, delta * body.PhysicsBody.Mass );
		}
		else if ( projectile.IsValid() ) projectile.Velocity += delta;
	}

	void Capture( GameObject target, Rigidbody body = null, Projectile projectile = null, bool temporary = false )
	{
		PhysicsOwnership ownership = null;
		if ( body.IsValid() && !PhysicsOwnership.TryBorrow( body, target, out ownership ) ) return;
		if ( target.IsProxy ) return;
		var bounds = target.GetBounds();
		var outward = WorldRotation.Up;
		var clearance = MathF.Abs( (bounds.Center - target.WorldPosition).Dot( outward ) )
			+ bounds.Size.Dot( outward.Abs() ) * 0.5f;
		_cargo.Enqueue( new Cargo( target, projectile, ownership, projectile?.FlightAge ?? 0, clearance, temporary ) );
		target.Enabled = false;
		PlaySound( "TrapObject" );
	}

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent death )
	{
		if ( death.Victim != _capturingVictim || death.DamageInfo.Weapon != GameObject || !death.CreateRagdoll ) return;
		var renderer = death.Victim.GetComponent<PlayerController>()?.Renderer;
		if ( !renderer.IsValid() || !renderer.Model.IsValid() ) return;

		// Sandbox player corpses are local to each client and aren't returned in OnDied.
		// Replace that corpse with one the host can hold and eject.
		_capturingPlayerRenderer = renderer;
		death.CreateRagdoll = false;
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( death.Victim != _capturingVictim || death.DamageInfo.Weapon != GameObject ) return;
		if ( death.Ragdoll.IsValid() )
			Capture( death.Ragdoll );
		else if ( _capturingPlayerRenderer.IsValid() )
			CapturePlayerRagdoll( _capturingPlayerRenderer );
	}

	void CapturePlayerRagdoll( SkinnedModelRenderer source )
	{
		var corpse = new GameObject( false, "Gravity Tripmine Ragdoll" ) { WorldTransform = source.WorldTransform };
		corpse.Tags.Add( "ragdoll", "removable" );
		var renderer = corpse.AddComponent<SkinnedModelRenderer>();
		renderer.CopyFrom( source );
		renderer.UseAnimGraph = false;
		foreach ( var clothing in source.GameObject.Children.Where( x => x.Tags.Has( "clothing" ) ).SelectMany( x => x.GetComponents<SkinnedModelRenderer>() ) )
		{
			var item = new GameObject( corpse, true, clothing.GameObject.Name ).AddComponent<SkinnedModelRenderer>();
			item.CopyFrom( clothing );
			item.BoneMergeTarget = renderer;
		}
		var physics = corpse.AddComponent<ModelPhysics>();
		physics.Model = renderer.Model;
		physics.Renderer = renderer;

		corpse.Enabled = true;
		physics.CopyBonesFrom( source, true );
		Capture( corpse, temporary: true );
		corpse.NetworkSpawn( false, null );
	}

	void Release( Cargo cargo )
	{
		var target = cargo.Object;
		if ( !target.IsValid() ) return;
		var outward = WorldRotation.Up;
		target.WorldPosition = WorldPosition + outward * (cargo.Clearance + 16);
		var velocity = outward * ReleaseSpeed;
		if ( cargo.Projectile.IsValid() )
		{
			cargo.Projectile.FlightAge = cargo.FlightAge;
			cargo.Projectile.Velocity = velocity;
		}

		target.Enabled = true;
		if ( target.GetComponent<Rigidbody>() is { MotionEnabled: true } body )
			body.Velocity = velocity;
		if ( target.GetComponent<ModelPhysics>() is { Mass: > 0 } ragdoll )
		{
			// Distribute one impulse across the ragdoll so its bones leave at the same speed.
			var velocityPerMass = RagdollImpulse / ragdoll.Mass;
			foreach ( var part in ragdoll.Bodies )
			{
				if ( part.Component is { MotionEnabled: true } bone )
					bone.ApplyImpulse( outward * (bone.Mass * velocityPerMass) );
			}

			if ( cargo.Temporary )
				target.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 30;
		}
		cargo.Ownership?.Release();
	}

	public override void OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && !Triggered && damage.Damage > 0 ) Deactivate();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		if ( Pulling )
			_vortex ??= MountedEffects.Attach( "gravtrip_pull_suck", GameObject, MountName, new Transform( Vector3.Zero, Rotation.LookAt( Vector3.Up ) ) );
		else if ( _vortex.IsValid() )
			_vortex.Destroy();
	}

	protected override void OnDestroy()
	{
		// Removing an active mine must not leave its cargo disabled in the scene.
		if ( !Networking.IsHost || Scene.IsDestroyed ) return;
		while ( _cargo.TryDequeue( out var cargo ) ) Release( cargo );
	}
}

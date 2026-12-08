using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FlameProjectile : Component
{
	[Property] public GameObject Fire { get; set; }
	[Property] public GameObject GroundFire { get; set; }
	[Property] public float Growth { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float MultiplayerDamage { get; set; }
	[Property] public float Momentum { get; set; }
	[Property] public float Lifetime { get; set; }

	GameObject attacker;
	Vector3 velocity;
	[Sync( SyncFlags.FromHost )] TimeUntil expires { get; set; }
	ParticleEffect particles;
	Vector2 sizes;

	internal void Launch( GameObject owner, Vector3 ownerVelocity )
	{
		attacker = owner;
		var forward = WorldRotation.Forward;
		velocity = forward * (Speed + 0.4f * System.MathF.Max( 0, Vector3.Dot( ownerVelocity, forward ) ));
		expires = Lifetime;
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		particles = Fire.Clone( global::Transform.Zero, GameObject ).GetComponentInChildren<ParticleEffect>();
		sizes = new( particles.Scale.Evaluate( 0, 0 ), particles.Scale.Evaluate( 1, 0 ) );
		UpdateSize();
	}

	protected override void OnUpdate()
	{
		if ( particles.IsValid() ) UpdateSize();
	}

	void UpdateSize()
	{
		// Only the end of the particle's size curve grows as the projectile travels.
		float age = (Lifetime - expires).Clamp( 0, Lifetime );
		particles.Scale = new ParticleFloat( sizes.x, sizes.y + Growth * age ) { Evaluation = ParticleFloat.EvaluationType.Life };
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( expires <= 0 ) { GameObject.Destroy(); return; }
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * Time.Delta ).Radius( Radius )
			.IgnoreGameObjectHierarchy( attacker ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes().Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return;
		bool wall = hit.GameObject.GetComponentInParent<IDamageable>() is null && hit.Body?.BodyType != PhysicsBodyType.Dynamic;
		BaseCombatWeapon.ShootBullet( hit, Networking.IsActive ? MultiplayerDamage : Damage, Momentum, attacker, GameObject, ["burn"], hitboxTags: false );
		if ( wall )
		{
			var fire = GroundFire.Clone( WorldPosition );
			fire.GetComponent<GroundFire>().Ignite( attacker );
			fire.NetworkSpawn();
		}
		GameObject.Destroy();
	}
}

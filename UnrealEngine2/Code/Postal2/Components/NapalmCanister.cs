using Sandbox;
using Sandbox.Npcs;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class NapalmCanister : Component, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float TossZ { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float MinimumBounceSpeed { get; set; }
	[Property] public float Rebound { get; set; }
	[Property] public float Spin { get; set; }
	[Property] public float BounceSpin { get; set; }
	[Property] public float SpinDamping { get; set; }
	[Property] public SoundFile BounceSound { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Mass { get; set; }
	[Property] public float Momentum { get; set; }
	[Property] public GameObject Blast { get; set; }
	[Sync( SyncFlags.FromHost )] GameObject owner { get; set; }
	[Sync( SyncFlags.FromHost )] bool leaking { get; set; }
	TimeUntil startLeak;
	bool onContact, bounced;
	Vector3 velocity;
	Angles spin;
	float damping, spinRate;
	TimeUntil expiry;

	internal void Launch( GameObject attacker, Vector3 aim, Vector3 motion, bool impact )
	{
		owner = attacker;
		shooter = attacker?.GetComponent<PlayerController>();
		onContact = impact;
		startLeak = 0.25f;
		var forward = motion.Dot( aim );
		velocity = aim * (Speed + Math.Max( 0, forward ) * 0.4f + forward) + Vector3.Up * TossZ;
		damping = Rebound;
		SetSpin( Spin );
		expiry = Lifetime;
	}

	void SetSpin( float rate )
	{
		spinRate = rate;
		float RandomRate() => Game.Random.Float( -rate, rate );
		spin = new( RandomRate(), RandomRate(), RandomRate() );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		if ( expiry <= 0 ) { GameObject.Destroy(); return; }
		if ( onContact && startLeak <= 0 ) leaking = true;
		var dt = Time.Delta;
		if ( leaking ) TraceStream( dt );
		velocity += Acceleration * dt;
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * dt ).Radius( Radius )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		if ( owner.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( owner );
		var hit = trace.Run();
		WorldPosition = hit.EndPosition;
		WorldRotation *= Rotation.From( spin * dt );
		if ( !hit.Hit ) return;
		bool pawn = hit.GameObject.IsValid() && (hit.GameObject.GetComponentInParent<BaseNpc>().IsValid() || hit.GameObject.GetComponentInParent<PlayerController>().IsValid());
		if ( hit.Body is { BodyType: not PhysicsBodyType.Static } || pawn )
			BaseCombatWeapon.ShootBullet( hit, Damage, Momentum, owner, GameObject, ["blunt"], hitboxTags: false );
		if ( onContact || velocity.Length < MinimumBounceSpeed && Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * (100 * Units.InchesPerUnit) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit )
		{
			Explode( WorldPosition, hit.Normal, pawn, hit.Normal.z > 0.8f && hit.Body?.BodyType == PhysicsBodyType.Static );
			return;
		}
		float side = Game.Random.Float( -0.5f, 0.5f );
		velocity = pawn ? velocity.Cross( Vector3.Up ) * (side < 0 ? -damping : damping)
			: damping * (velocity - 2 * hit.Normal * velocity.Dot( hit.Normal ) + velocity.Cross( hit.Normal ) * (Math.Abs( side ) > 0.1f ? Math.Sign( side ) * 0.5f : side));
		damping = damping < 1 ? Rebound + 0.5f : Rebound - 0.25f;
		SetSpin( (bounced ? spinRate : BounceSpin) * SpinDamping );
		bounced = true;
		leaking = true;
		WorldPosition += hit.Normal * 0.1f;
		PlayBounce();
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || damage.Tags.Has( "burn" ) || damage.Damage <= 0 ) return;
		Health -= damage.Damage;
		if ( Health <= 0 ) Explode( damage.Position, Vector3.Up, false, false );
		else if ( damage.Impulse is { } impulse ) velocity += impulse / Mass;
	}

	void Explode( Vector3 position, Vector3 normal, bool pawn, bool ground )
	{
		if ( trail.IsValid() ) trail.Ignite( position );
		var blast = Blast.Clone( position, Rotation.FromToRotation( Vector3.Up, normal ) );
		blast.GetComponent<Explosion>().Ignite( owner, pawn, ground );
		if ( ground ) blast.GetComponent<MolotovFireColumn>().IgniteGround( owner );
		blast.NetworkSpawn();
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBounce()
	{
		if ( !Application.IsDedicatedServer && Sound.PlayFile( BounceSound ) is { } sound && sound.IsValid() ) sound.Position = WorldPosition;
	}
}

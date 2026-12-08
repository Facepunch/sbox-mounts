using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GrenadeCat : Component, Component.ICollisionListener, Component.IDamageable
{
	[Property] public SkinnedModelRenderer Visual { get; set; }
	[Property] public GameObject Payload { get; set; }
	[Property] public GameObject Explosion { get; set; }
	[Property] public float Fuse { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Acceleration { get; set; }
	[Property] public float Health { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }
	[Sync( SyncFlags.FromHost )] bool Grounded { get; set; }
	[Sync( SyncFlags.FromHost )] bool Running { get; set; }
	GameObject thrower;
	TimeUntil? fuse;
	TimeUntil nextSearch;
	BaseNpc target;
	Vector3? destination;

	internal void Arm( GameObject attacker )
	{
		thrower = attacker;
		fuse = Fuse;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !fuse.HasValue ) return;
		if ( fuse.Value <= 0 ) { Detonate(); return; }
		if ( !Grounded ) return;
		if ( nextSearch <= 0 )
		{
			nextSearch = 0.25f;
			target = CatTarget.FindTarget( GameObject, 2400 * Units.InchesPerUnit );
			if ( !target.IsValid() && (!destination.HasValue || WorldPosition.Distance( destination.Value ) <= Body.GetComponent<BoxCollider>().Scale.x) )
				destination = Scene.NavMesh.GetRandomPoint( WorldPosition, 2048 * Units.InchesPerUnit );
		}
		var goal = target.IsValid() && target.Health > 0 ? target.WorldPosition : destination;
		var direction = goal.HasValue ? (goal.Value - WorldPosition).WithZ( 0 ).Normal : Vector3.Zero;
		var velocity = Body.Velocity;
		Body.Velocity = velocity + (direction * Speed - velocity.WithZ( 0 )).ClampLength( Acceleration * Time.Delta );
		Running = !direction.IsNearZeroLength;
		if ( Running ) WorldRotation = Rotation.LookAt( direction );
	}

	protected override void OnUpdate()
	{
		Visual.Animation.Parameters.TrySet( "grounded", Grounded );
		Visual.Animation.Parameters.TrySet( "running", Running );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !fuse.HasValue || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		if ( !other.IsValid() ) return;
		if ( other.GetComponentInParent<BaseNpc>() is { Health: > 0 } || (Grounded && other.GetComponentInParent<PlayerController>() is { } player && BaseNpc.IsLiveTarget( player.GameObject )) ) Detonate();
		else if ( collision.Contact.Normal.z > 0.65f ) Grounded = true;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !fuse.HasValue || damage.Damage <= 0 ) return;
		Health -= damage.Damage;
		if ( damage.Damage >= Health * 0.5f ) Detonate();
	}

	void Detonate()
	{
		fuse = null;
		var blast = Explosion.Clone( Payload.WorldPosition );
		blast.GetComponent<Explosion>().Ignite( thrower, false, Grounded );
		blast.NetworkSpawn();
		GameObject.Destroy();
	}
}

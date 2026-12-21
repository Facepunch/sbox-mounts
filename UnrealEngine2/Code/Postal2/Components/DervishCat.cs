using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class DervishCat : Component, Component.ICollisionListener, Component.IDamageable
{
	[Property] public SkinnedModelRenderer Visual { get; set; }
	[Property] public GameObject MoveEffects { get; set; }
	[Property] public GameObject AttackEffects { get; set; }
	[Property] public GameObject DeathEffect { get; set; }
	[Property] public SoundEvent DeathSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public Material[] Skins { get; set; }
	[Property] public Model SpinModel { get; set; }
	[Property] public Graph SpinGraph { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Acceleration { get; set; }
	[Property] public float GroundSpeed { get; set; }
	[Property] public float EndRadius { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public Npcs.CatchableCat.SeverHit Sever { get; set; }
	[Property] public float AttachTimeout { get; set; }
	[Property] public float MaxDuration { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }
	[Sync( SyncFlags.FromHost )] int Skin { get; set; }
	[Sync( SyncFlags.FromHost )] bool Spinning { get; set; }
	TimeUntil expiry, nextSearch;
	BaseNpc target;
	[Sync( SyncFlags.FromHost )] bool Attached { get; set; }
	TimeSince lastDamage, lastHealthLoss;
	Vector3? destination;

	internal void Launch()
	{
		Skin = Game.Random.Int( 0, Skins.Length - 1 );
		Body.Velocity = WorldRotation.Forward * Speed;
	}

	protected override void OnStart() => Visual.Materials.SetOverride( 0, Skins[Skin] );

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || Attached || collision.Other.IsTrigger ) return;
		var pawn = collision.Other.GameObject.GetComponentInParent<BaseNpc>();
		if ( pawn.IsValid() && pawn.Health > 0 )
		{
			if ( pawn.GameObject.Tags.Has( "postal2_cat" ) ) return;
			if ( Spinning && Sever.TryApply( GameObject, pawn ) ) return;
			Spinning = Attached = true;
			target = pawn;
			if ( pawn is Npcs.MountedPawn person ) person.CatAttached( GameObject );
			Body.Velocity = Vector3.Zero;
			Body.MotionEnabled = false;
			lastDamage = lastHealthLoss = 0;
			return;
		}
		if ( Spinning || collision.Contact.Normal.z < 0.65f ) return;
		Spinning = true;
		Body.Gravity = false;
		Body.Velocity = Vector3.Zero;
		expiry = Game.Random.Float( MaxDuration * 0.5f, MaxDuration );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Spinning ) return;
		if ( Attached )
		{
			if ( !target.IsValid() || target.Health <= 0 || lastHealthLoss >= AttachTimeout )
			{
				Burst();
				return;
			}
			WorldPosition = target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
			if ( lastDamage > 0.4f )
			{
				lastDamage -= 0.4f;
				float health = target.Health;
				var damage = new DamageInfo( Damage, GameObject, GameObject ) { Position = WorldPosition, Impulse = Vector3.Random.Normal * (10000 * Units.InchesPerUnit) };
				damage.Tags.Add( "slash" );
				((IDamageable)target).OnDamage( damage );
				if ( target.IsValid() && target.Health < health ) lastHealthLoss = 0;
			}
			return;
		}
		if ( !target.IsValid() || target.Health <= 0 ) target = null;
		if ( target is null && nextSearch <= 0 )
		{
			nextSearch = 0.25f;
			target = CatTarget.FindTarget( GameObject, 600 * Units.InchesPerUnit );
			if ( target is null && (!destination.HasValue || WorldPosition.Distance( destination.Value ) <= EndRadius) )
				destination = Scene.NavMesh.GetRandomPoint( WorldPosition, 2048 * Units.InchesPerUnit );
		}

		var goal = target?.WorldPosition ?? destination;
		var direction = goal.HasValue ? (goal.Value - WorldPosition).WithZ( 0 ).Normal : Vector3.Zero;
		var current = Body.Velocity.WithZ( 0 );
		Body.Velocity = current + (direction * GroundSpeed - current).ClampLength( Acceleration * Time.Delta );
	}

	protected override void OnUpdate()
	{
		if ( !Spinning ) return;
		if ( !Application.IsDedicatedServer )
		{
			MoveEffects.Enabled = !Attached;
			AttackEffects.Enabled = Attached;
		}
		if ( Visual.Model != SpinModel )
		{
			Visual.Model = SpinModel;
			Visual.Animation.Graph = SpinGraph;
			Visual.Materials.SetOverride( 0, Skins[Skin] );
		}
		if ( Networking.IsHost && !Attached && expiry <= 0 ) Burst();
	}

	void Burst()
	{
		if ( GameObject.IsDestroyed ) return;
		PlayBurst( WorldPosition, Spinning );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBurst( Vector3 position, bool spinning )
	{
		if ( Application.IsDedicatedServer ) return;
		DeathEffect.Clone( position );
		if ( spinning ) Sound.Play( EndSound, position );
		Sound.Play( DeathSound, position );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && damage.Damage > 0 ) Burst();
	}
}

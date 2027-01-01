using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;

namespace Prey;

/// <summary>What a Typhon fires: it flies at whom it's meant for, turning after them only so quickly, and goes off at what it hits.</summary>
public sealed class TyphonShot : Component
{
	[Sync( SyncFlags.FromHost )] public int Look { get; set; }
	[Sync( SyncFlags.FromHost )] public float Size { get; set; } = 10;

	/// <summary>It takes the mind of whom it hits, and does them no harm.</summary>
	[Sync( SyncFlags.FromHost )] public bool Takes { get; set; }

	/// <summary>It's the larger of its kind.</summary>
	[Sync( SyncFlags.FromHost )] public bool Large { get; set; }

	Typhon owner;
	GameObject target;
	Move move;
	Vector3 velocity;
	TimeSince age;
	bool done;

	internal static void Fire( Typhon owner, Move move, Vector3 from, Vector3 direction, GameObject target )
	{
		var go = owner.Scene.CreateObject( true );
		go.Name = "Typhon shot";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = from;
		var shot = go.AddComponent<TyphonShot>();
		(shot.owner, shot.move, shot.target) = (owner, move, target);
		shot.velocity = direction * move.ShotSpeed * Space.Metre;
		shot.Look = (int)move.Shot;
		shot.Takes = move.Kind == MoveKind.Control;
		shot.Large = TyphonDress.Large( owner.Kind );
		// What it leaves behind goes by the way that it faces
		go.WorldRotation = Rotation.LookAt( direction );
		shot.Size = 5 + (shot.Takes ? 2 : move.ShotBlast) * 5;
		go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		age = 0;
		if ( EffectPlayer.At( Scene, new Transform( WorldPosition ), GameObject, 0, 1, TyphonDress.Shot( (ShotLook)Look, Takes, Large ) ) is null )
			TyphonEffects.BuildShot( GameObject, (ShotLook)Look, Size );
		TyphonSpot.Put( GameObject, Takes && (ShotLook)Look == ShotLook.Psychic ? "Play_Telepath_Corrupt_Projectile" : (ShotLook)Look switch { ShotLook.Electric => "Play_Phantom_Voltaic_Projectile_LP", ShotLook.Psychic => "Play_Telepath_Projectile_KineticBlast_Fire", _ => "Play_Phantom_KineticBlast" } );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || done || move is null )
			return;

		float delta = Time.Delta;
		if ( target.IsValid() )
		{
			var to = (Typhon.MiddleOf( target ) - WorldPosition).Normal;
			float apart = MathX.RadianToDegree( MathF.Acos( Math.Clamp( velocity.Normal.Dot( to ), -1, 1 ) ) );
			// Once it's past them, it's past them
			if ( apart is > 0.01f and < 80 )
				velocity = Vector3.Slerp( velocity.Normal, to, Math.Min( move.ShotTurn * delta / apart, 1 ) ).Normal * velocity.Length;
		}

		var next = WorldPosition + velocity * delta;
		var trace = Scene.Trace.Sphere( 5, WorldPosition, next ).WithoutTags( "trigger" );
		if ( owner.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( owner.GameObject );
		var hit = trace.UseHitboxes().Run();
		if ( hit.Hit && (hit.GameObject?.GetComponentInParent<Typhon>() is not { } typhon || owner.IsValid() && owner.IsFoe( typhon )) )
		{
			GoOff( hit.HitPosition );
			return;
		}

		WorldPosition = next;
		WorldRotation = Rotation.LookAt( velocity );
		if ( age > 7 )
			GoOff( next );
	}

	void GoOff( Vector3 at )
	{
		done = true;
		float radius = move.ShotBlast * Space.Metre;
		var (look, sound) = (ShotLook)Look switch
		{
			ShotLook.Electric => (BurstLook.Electric, "Play_Phantom_Voltaic_Electric_Explosion"),
			ShotLook.Psychic => (BurstLook.Psychic, "Play_Telepath_Projectile_KineticBlast_End"),
			_ => (BurstLook.Kinetic, "Play_Phantom_Impact_KineticBlast"),
		};
		TyphonBurst.Make( Scene, at, Takes ? Space.Metre : radius, look, sound, TyphonDress.Hit( (ShotLook)Look, Takes, Large ) );
		if ( Takes )
		{
			if ( owner.IsValid() && owner.CanTake( target ) && Typhon.MiddleOf( target ).Distance( at ) < 2 * Space.Metre )
			{
				if ( target.GetComponent<Robot>() is { } robot )
					robot.Take( owner );
				else
					TyphonThrall.Take( owner, target.GetComponent<BaseNpc>() );
			}
		}
		else if ( owner.IsValid() )
		{
			foreach ( var victim in Typhon.Victims( Scene, at, radius, owner ).ToArray() )
			{
				float far = Math.Clamp( Typhon.MiddleOf( victim ).Distance( at ) / radius, 0, 1 );
				var away = (Typhon.MiddleOf( victim ) - at).WithZ( 0 ).Normal;
				owner.Hurt( victim, move.Damage * (1 - far * 0.5f), velocity.Normal );
				if ( (ShotLook)Look == ShotLook.Electric )
					Typhon.StunRobot( victim );
				owner.Push( victim, (away * 0.5f + velocity.Normal.WithZ( 0 ) * 0.5f + Vector3.Up * 0.35f) * move.Push * Space.Metre );
			}
		}
		if ( !Takes && owner.IsValid() && owner.Kind.Machines )
			TyphonHazard.Leave( owner, at - velocity.Normal * 8 );
		DestroyGameObject();
	}
}

/// <summary>Something a Poltergeist threw, which hurts the first it hits.</summary>
public sealed class TyphonThrown : Component, Component.ICollisionListener
{
	Typhon owner;
	float damage;
	TimeSince age;
	Rigidbody body;
	bool landed, hurts;

	internal void Set( Typhon owner, float damage )
	{
		(this.owner, this.damage) = (owner, damage);
		age = 0;
		body = GetComponent<Rigidbody>();
		if ( !body.IsValid() )
			return;
		// S&box would have a heavy box kill anyone on top of that
		hurts = body.EnableImpactDamage;
		body.EnableImpactDamage = false;
	}

	protected override void OnDestroy()
	{
		if ( hurts && body.IsValid() )
			body.EnableImpactDamage = true;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		var other = collision.Other.GameObject;
		if ( landed || !owner.IsValid() || !other.IsValid() || other.GetComponentInParent<Typhon>() is { } typhon && !owner.IsFoe( typhon ) || age > 2.5f )
			return;
		if ( other.GetComponentInParent<IDamageable>() is Component hurt )
		{
			landed = true;
			owner.Hurt( hurt.GameObject, damage, (hurt.WorldPosition - WorldPosition).Normal );
		}
	}

	protected override void OnUpdate()
	{
		if ( age > 2.5f )
			Destroy();
	}
}

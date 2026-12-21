using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CowContact : Component, Component.ICollisionListener
{
	[Property] public bool IgnoresMilkBucket { get; set; }
	[Property] public float RunDamage { get; set; }
	[Property] public float Mass { get; set; }
	[Property] public float Duration { get; set; }

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		var npc = other.GetComponentInParent<BaseNpc>();
		var player = other.GetComponentInParent<PlayerController>();
		var actor = npc?.GameObject ?? player?.GameObject;
		if ( actor is null && (other.Tags.Has( "projectile" ) || other.GetComponent<ZombieHead>().IsValid()) ) actor = other;
		var cow = GetComponent<MountedPawn>();
		if ( !actor.IsValid() )
		{
			if ( cow.IsValid() && collision.Other.Body.BodyType is (PhysicsBodyType.Static or PhysicsBodyType.Keyframed) && System.MathF.Abs( collision.Contact.Normal.z ) < 0.5f )
				cow.HitWallDuringCharge();
			return;
		}
		if ( !cow.IsValid() || cow.TryRunningBump( this, actor, npc, collision.Contact.Point ) ) return;
		if ( IgnoresMilkBucket && actor.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is Weapons.Bucket ) return;
		var offset = (actor.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		if ( !actor.Tags.Has( "postal2_awcow" ) && Vector3.Dot( WorldRotation.Forward, offset ) < -0.5f )
		{
			cow.KickBehind( this );
			return;
		}

		if ( MountedPawn.IsRunningOnContact( npc, player ) ) cow.StartleWhileWalking();
	}
}

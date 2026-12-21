using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class ElephantContact : Component, Component.ICollisionListener
{
	[Property] public float Mass { get; set; }
	[Property] public bool FrontOnly { get; set; }

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var elephant = GetComponent<MountedPawn>();
		if ( elephant.Health <= 0 ) return;
		var other = collision.Other.GameObject;
		var npc = other.GetComponentInParent<BaseNpc>();
		var player = other.GetComponentInParent<PlayerController>();
		var victim = npc?.GameObject ?? player?.GameObject;
		if ( !BaseNpc.IsLiveTarget( victim ) || npc == elephant || npc is { Health: <= 0 } ) return;
		if ( !elephant.IsCharging )
		{
			if ( npc is not MountedPawn { Animal: true } && MountedPawn.IsRunningOnContact( npc, player ) )
				elephant.StartRampageWhileWalking();
			return;
		}
		var direction = (victim.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		if ( FrontOnly && Vector3.Dot( WorldRotation.Forward, direction ) <= 0.9f ) return;

		var impulse = BaseNpc.GetVelocity( GameObject ).WithZ( 0 ) * Mass;
		impulse.z = impulse.Length * Game.Random.Float( 0.5f, 0.8f );
		if ( npc is not MountedPawn { Rearing: not null } )
			elephant.FinishCharge( stomp: npc is MountedPawn { Animal: true } );

		elephant.ApplyAnimalImpact( victim, victim.GetComponentInChildren<IDamageable>(), WorldPosition, collision.Contact.Point, impulse );
	}
}

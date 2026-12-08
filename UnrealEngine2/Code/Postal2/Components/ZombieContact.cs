using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class ZombieContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		var actor = other.GetComponentInParent<BaseNpc>()?.GameObject ?? other.GetComponentInParent<PlayerController>()?.GameObject;
		if ( actor.IsValid() ) GetComponent<MountedPawn>().OnZombieContact( actor );
	}
}

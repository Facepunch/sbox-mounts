using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class DogContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		if ( collision.Other.GameObject.GetComponentInParent<PlayerController>() is { } player )
			GetComponent<MountedPawn>().BumpedByOwner( player );
	}
}

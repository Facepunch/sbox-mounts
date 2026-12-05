using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class DogContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var dog = GetComponent<MountedPawn>();
		dog.PounceContact( collision.Other.GameObject, collision.Contact.Point );
		if ( collision.Other.GameObject.GetComponentInParent<PlayerController>() is { } player )
			dog.DogBumped( player.GameObject, player.BodyHeight );
		else if ( collision.Other.GameObject.GetComponentInParent<MountedPawn>() is { Animal: false } person )
			dog.DogBumped( person.GameObject, person.GetComponent<NavMeshAgent>().Height );
	}
}

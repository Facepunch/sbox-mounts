using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class DogContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var dog = GetComponent<MountedPawn>();
		if ( !dog.IsValid() || dog.Health <= 0 ) return;
		dog.PounceContact( collision.Other.GameObject, collision.Contact.Point );
		if ( collision.Other.GameObject.GetComponentInParent<DeadBodyMarker>() is { } body )
			dog.ReactToKickedBody( body );
		else if ( collision.Other.GameObject.GetComponentInParent<PlayerController>() is { } player )
			dog.DogBumped( player.GameObject, player.BodyHeight * player.WorldScale.z );
		else if ( collision.Other.GameObject.GetComponentInParent<MountedPawn>() is { Health: > 0 } pawn )
			dog.DogBumped( pawn.GameObject, pawn.ContactHeight );
	}
}

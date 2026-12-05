using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class BystanderContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		var pawn = GetComponent<MountedPawn>();
		if ( pawn.PlayerIsEnemy && other.GetComponentInParent<PlayerController>() is { } player )
			pawn.ReactToBump( player.GameObject );
		else if ( other.GetComponentInParent<BaseInventoryComponent>() is { ActiveItem: Weapons.Weapon { BumpStartsFight: true } } carrier )
			pawn.ReactToBump( carrier.GameObject );
	}
}

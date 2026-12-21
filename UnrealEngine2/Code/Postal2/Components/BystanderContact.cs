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
		if ( !pawn.IsValid() || pawn.Health <= 0 || !other.IsValid() ) return;

		if ( other.GetComponentInParent<DeadBodyMarker>() is { } body )
			pawn.ReactToBodyContact( body );
		else if ( other.GetComponentInParent<PlayerController>() is { } player )
			pawn.ReactToBump( player.GameObject, player.RunSpeed );
		else if ( other.GetComponentInParent<BaseNpc>() is { } npc )
			pawn.ReactToBump( npc.GameObject, npc.Movement?.RunSpeed ?? 0 );
	}
}

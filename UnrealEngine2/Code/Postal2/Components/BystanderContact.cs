using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class BystanderContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var carrier = collision.Other.GameObject.GetComponentInParent<BaseInventoryComponent>();
		if ( carrier?.ActiveItem is not Weapons.Weapon { BumpStartsFight: true } ) return;
		GetComponent<MountedPawn>().BumpedWithWeapon( carrier.GameObject );
	}
}

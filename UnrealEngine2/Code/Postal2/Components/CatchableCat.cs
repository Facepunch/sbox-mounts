using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CatchableCat : Component, Component.ICollisionListener
{
	[Property] public GameObject Pickup { get; set; }

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || collision.Other.IsTrigger ) return;
		var player = collision.Other.GameObject.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		var cat = GetComponent<BaseNpc>();
		if ( cat.Health <= 0 || cat.ActiveSchedule?.Priority >= SchedulePriorities.Survival ) return;
		if ( CatPickup.Catch( inventory, Pickup ) ) GameObject.Destroy();
	}
}

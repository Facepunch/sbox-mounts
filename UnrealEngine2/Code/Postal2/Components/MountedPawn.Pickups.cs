using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	internal static void OnPickupCollision( Weapons.Weapon item, Collision collision, ref GameObject thrower )
	{
		if ( !Networking.IsHost || thrower is null || collision.Other.IsTrigger ) return;
		if ( collision.Contact.Point.z >= item.WorldPosition.z || System.MathF.Abs( collision.Contact.Normal.z ) < 0.7f ) return;
		var support = collision.Other.GameObject;
		if ( support.GetComponentInParent<BaseNpc>().IsValid() || support.GetComponentInParent<PlayerController>().IsValid() ) return;

		var owner = thrower;
		thrower = null;
		if ( item.ZombieGrab is { } grab && Game.Random.Float() < grab.Chance ) NoticeZombiePickup( item, grab );
		if ( owner.IsValid() && owner.GetComponent<PlayerController>().IsValid() ) CallDogs( item, item.FetchAnimalClass, owner );
	}
}

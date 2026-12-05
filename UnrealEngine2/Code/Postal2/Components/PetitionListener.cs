using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

// A bystander remembers the conversation even if another player brings a clipboard.
public sealed class PetitionListener : Component
{
	internal BystanderRequest Speaker { get; set; }
	internal int Requests { get; set; }

	internal bool TryBegin( BystanderRequest request )
	{
		if ( Speaker.IsValid() && Speaker.IsActive ) return false;
		Speaker = request;
		GetComponent<Npcs.MountedPawn>()?.ListenTo( this );
		return true;
	}

	internal int Answer( BaseNpc npc, GameObject player )
	{
		if ( Requests < 0 ) return 3;
		var stance = npc.GetDisposition( player );
		if ( ++Requests >= 3 )
		{
			Requests = -1;
			var armed = npc.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon;
			return armed && stance is Disposition.Friendly or Disposition.Neutral ? Agree() : 2;
		}
		if ( stance == Disposition.Friendly ) return Agree();
		if ( stance != Disposition.Neutral ) return 2;
		return Game.Random.Int( 1, 3 ) <= Requests ? Agree() : 1;
	}

	int Agree()
	{
		// An interrupted offer can be retried until the item records the exchange.
		Requests = 0;
		return 0;
	}
}

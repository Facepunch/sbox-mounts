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

	internal int? Answer( BaseNpc npc, GameObject player )
	{
		if ( Requests < 0 ) return 3;
		var stance = npc.GetDisposition( player );
		var pawn = npc as Npcs.MountedPawn;
		bool friendly = stance == Disposition.Friendly || (stance == Disposition.Neutral && pawn is { PlayerIsFriend: true });
		if ( ++Requests >= 3 )
		{
			Requests = -1;
			bool armed = pawn?.FarFirearm is not null || npc.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon;
			if ( armed && (friendly || (stance == Disposition.Neutral && pawn is not { Authority: true })) ) return Agree();
			if ( !armed && pawn is { SafeDistance: > 0 } && Game.Random.Float() > pawn.Rebel )
			{
				pawn.FleeFromThreat( player );
				return null;
			}
			return 2;
		}
		if ( friendly ) return Agree();
		if ( stance != Disposition.Neutral || (pawn.IsValid() && Game.Random.Float() < pawn.Rebel) ) return 2;
		return Game.Random.Int( 1, 3 ) <= Requests ? Agree() : 1;
	}

	int Agree()
	{
		// An interrupted offer can be retried until the item records the exchange.
		Requests = 0;
		return 0;
	}
}

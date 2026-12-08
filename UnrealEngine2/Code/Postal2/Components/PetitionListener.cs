using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

internal enum PetitionAnswer { Agree, Apologize, Refuse, Bothered, TellOff }

// A bystander remembers the conversation even if another player brings a clipboard.
public sealed class PetitionListener : Component
{
	internal BystanderRequest Speaker { get; set; }
	internal int Requests { get; private set; }
	internal bool HasSeenChampPhoto { get; set; }

	internal bool TryBegin( BystanderRequest request )
	{
		if ( Speaker.IsValid() && Speaker.IsActive ) return false;
		Speaker = request;
		GetComponent<Npcs.MountedPawn>()?.ListenTo( this );
		return true;
	}

	internal PetitionAnswer? Answer( BaseNpc npc, GameObject player )
	{
		if ( npc is Npcs.MountedPawn { TellOffLines.Length: > 0 } ) return PetitionAnswer.TellOff;
		if ( Requests < 0 ) return PetitionAnswer.Bothered;
		var stance = npc.GetDisposition( player );
		var pawn = npc as Npcs.MountedPawn;
		bool friendly = stance == Disposition.Friendly || (stance == Disposition.Neutral && pawn is { PlayerIsFriend: true });
		if ( ++Requests >= 3 )
		{
			Requests = -1;
			bool armed = pawn?.HasViolentWeapon ?? (npc.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon);
			if ( pawn is { RefusesDonations: true } )
			{
				if ( !armed ) return PetitionAnswer.Refuse;
				pawn.Confront( player );
				return null;
			}
			if ( armed && !friendly && pawn is { Authority: true } )
			{
				pawn.RespondToThreateningRequest( Speaker );
				return null;
			}
			if ( armed && (pawn is { Authority: false } || friendly || stance == Disposition.Neutral) ) return Agree();
			if ( !armed && pawn is { SafeDistance: > 0 } && Game.Random.Float() > pawn.Rebel )
			{
				pawn.FleeFromThreat( player );
				return null;
			}
			return PetitionAnswer.Refuse;
		}
		if ( pawn is { RefusesDonations: true } ) return PetitionAnswer.Refuse;
		if ( friendly ) return Agree();
		if ( stance != Disposition.Neutral || (pawn.IsValid() && Game.Random.Float() < pawn.Rebel) ) return PetitionAnswer.Refuse;
		return Game.Random.Int( 1, 3 ) <= Requests ? Agree() : PetitionAnswer.Apologize;
	}

	internal void CompleteExchange()
	{
		Requests = -1;
		GetComponent<Npcs.MountedPawn>()?.GestureWhileTalking();
	}

	PetitionAnswer Agree()
	{
		// An interrupted offer can be retried until the item records the exchange.
		Requests = 0;
		return PetitionAnswer.Agree;
	}
}

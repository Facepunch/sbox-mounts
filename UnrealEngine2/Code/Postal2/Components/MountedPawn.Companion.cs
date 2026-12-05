using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	int affection;
	TimeUntil nextAffectionLoss;
	bool excited;

	void PlayedFetch( GameObject partner )
	{
		if ( CannotTrain ) return;
		Hero = partner;
		affection = System.Math.Min( 130, affection + 5 );
		excited = true;
		nextAffectionLoss = 30;
	}

	void HelpCompanion( GameObject victim, GameObject attacker )
	{
		if ( affection <= 0 || !Hero.IsValid() || ActiveSchedule is FetchSchedule { Carrying: true } ) return;
		var target = victim == Hero ? attacker : attacker == Hero ? victim : null;
		if ( !IsLiveTarget( target ) || target == quarry || ActiveSchedule is DogAttackSchedule attack && attack.Target == target ) return;
		if ( target.GetComponent<MountedPawn>() is { } pawn && (pawn.Hero == Hero || (attacker == Hero && pawn.PlayerIsFriend)) ) return;
		EndCurrentSchedule();
		danger = null;
		quarry = target;
	}

	void UpdateCompanion()
	{
		if ( !Hero.IsValid() ) affection = 0;
		else if ( affection < 130 && nextAffectionLoss <= 0 )
		{
			affection--;
			excited = false;
			nextAffectionLoss = 10;
		}

		if ( affection == 0 )
		{
			Hero = null;
			if ( ActiveSchedule is CompanionSchedule ) EndCurrentSchedule();
		}
	}

	sealed class CompanionSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			if ( dog.WorldPosition.Distance( dog.Hero.WorldPosition ) < 450 * Units.InchesPerUnit )
			{
				AddTask( new WaitTask( 0.5f ) );
				return;
			}

			var speed = dog.excited || dog.affection > 20 ? dog.Movement.RunSpeed
				: dog.affection > 8 ? dog.TrotSpeed : dog.Movement.WalkSpeed;
			AddTask( new MoveToTask( dog.Hero, Game.Random.Float( 70, 470 ) * Units.InchesPerUnit ) { Speed = speed } );
		}
	}
}
